# Paquets de l'extension asukey pour les boutiques des navigateurs (0.1.8).
#
#   powershell -ExecutionPolicy Bypass -File tools\webstore.ps1
#
# Résultat, dans release\boutiques\ :
#   asukey-extension-<version>-chrome.zip    Chrome Web Store ET Microsoft Edge Add-ons (même paquet)
#   asukey-extension-<version>-firefox.zip   addons.mozilla.org (manifeste Firefox renommé manifest.json)
#   empreintes.txt                           SHA-256 des deux paquets
# Le script vérifie d'abord l'extension : versions alignées, traductions complètes (français et anglais), aucun code
# chargé depuis Internet, autorisations attendues. Il refuse de créer les paquets si un point ne va pas.
# Fiches, justifications des autorisations et étapes de publication : docs\WEBSTORE.md.
param([string]$Version, [string]$Out)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$ext = Join-Path $root 'extension'
if (-not $Version) { $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if (-not $Out) { $Out = Join-Path (Join-Path $root 'release') 'boutiques' }
$problems = New-Object System.Collections.Generic.List[string]
function Problem($text) { $problems.Add($text) }

# ---------- Vérifications ----------
$chrome = Get-Content (Join-Path $ext 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$firefox = Get-Content (Join-Path $ext 'manifest.firefox.json') -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($m in @(@{ n = 'manifest.json'; v = $chrome }, @{ n = 'manifest.firefox.json'; v = $firefox })) {
    if ($m.v.version -ne $Version) { Problem "$($m.n) : version $($m.v.version), attendue $Version (lance tools\release.ps1 ou corrige le fichier)." }
    if ($m.v.manifest_version -ne 3) { Problem "$($m.n) : manifest_version 3 attendu." }
    $perms = @($m.v.permissions) | Sort-Object
    # contextMenus (0.2.1) : menu du clic droit, justifié dans docs\WEBSTORE.md.
    if (($perms -join ',') -ne 'activeTab,contextMenus,storage') { Problem "$($m.n) : autorisations inattendues ($($perms -join ', ')) : mets à jour docs\WEBSTORE.md (justifications) avant de publier." }
    if ((@($m.v.host_permissions) -join ',') -ne 'http://127.0.0.1:47920/*') { Problem "$($m.n) : host_permissions inattendues." }
    if ((@($m.v.optional_permissions) -join ',') -ne 'privacy') { Problem "$($m.n) : optional_permissions inattendues (attendu : privacy, voir docs\WEBSTORE.md)." }
}
$gecko = $firefox.browser_specific_settings.gecko
if (-not $gecko.id -or $gecko.id -like '*.local') { Problem 'manifest.firefox.json : identifiant Firefox (gecko.id) définitif requis.' }
if (-not $gecko.data_collection_permissions) { Problem 'manifest.firefox.json : data_collection_permissions obligatoire pour une nouvelle extension Firefox.' }

# Traductions : mêmes clés en français, en anglais et en espagnol, et chaque __MSG_xxx__ des manifestes existe.
$fr = Get-Content (Join-Path $ext '_locales\fr\messages.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$en = Get-Content (Join-Path $ext '_locales\en\messages.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$es = Get-Content (Join-Path $ext '_locales\es\messages.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$frKeys = @($fr.PSObject.Properties.Name); $enKeys = @($en.PSObject.Properties.Name)
$esKeys = @($es.PSObject.Properties.Name)
$missing = @($frKeys | Where-Object { $enKeys -notcontains $_ -or $esKeys -notcontains $_ }) + @(@($enKeys) + @($esKeys) | Where-Object { $frKeys -notcontains $_ })
if ($missing.Count) { Problem "Traductions incomplètes : $($missing -join ', ')" }
foreach ($k in [regex]::Matches((Get-Content (Join-Path $ext 'manifest.json') -Raw), '__MSG_(\w+)__') | ForEach-Object { $_.Groups[1].Value }) {
    if ($frKeys -notcontains $k) { Problem "Message $k absent des traductions." }
}
foreach ($lang in @(@{ n = 'fr'; d = $fr }, @{ n = 'en'; d = $en }, @{ n = 'es'; d = $es })) {
    if ($lang.d.extName.message.Length -gt 75) { Problem "Nom de l'extension ($($lang.n)) : 75 caractères au plus." }
    if ($lang.d.extDesc.message.Length -gt 132) { Problem "Description ($($lang.n)) : 132 caractères au plus." }
}

# Fichiers livrés : tout le dossier sauf les tests et le manifeste de l'autre navigateur.
$exclude = @('psl.test.js', 'manifest.firefox.json', '.DS_Store', 'Thumbs.db')
$files = Get-ChildItem $ext -Recurse -File | Where-Object { $exclude -notcontains $_.Name -and $_.Extension -ne '.md' } |
    ForEach-Object { $_.FullName.Substring($ext.Length + 1).Replace('\', '/') } | Sort-Object
# Aucun code distant (règle des boutiques pour Manifest V3) ni évaluation de texte.
foreach ($f in $files | Where-Object { $_ -match '\.(js|html)$' }) {
    $text = Get-Content (Join-Path $ext $f) -Raw -Encoding UTF8
    if ($text -match '<script[^>]+src\s*=\s*["'']?https?:') { Problem "$f : script chargé depuis Internet." }
    if ($text -match '\beval\s*\(|new\s+Function\s*\(|importScripts\s*\(\s*["'']https?:') { Problem "$f : évaluation de code (eval, new Function, importScripts distant)." }
}
foreach ($icon in '16', '32', '48', '128') { if ($files -notcontains "icon$icon.png") { Problem "icon$icon.png manquant." } }

if ($problems.Count) {
    Write-Host "L'extension n'est pas prête pour les boutiques :" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  • $_" -ForegroundColor Red }
    throw "Extension non prête pour les boutiques ($($problems.Count) point(s) à corriger)."
}

# ---------- Paquets ----------
Add-Type -AssemblyName System.IO.Compression
New-Item -ItemType Directory -Force $Out | Out-Null
function New-ExtensionZip($zipPath, [hashtable]$replace) {
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    $stream = [IO.File]::Open($zipPath, 'CreateNew')
    $zip = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files) {
            $source = if ($replace.ContainsKey($name)) { $replace[$name] } else { Join-Path $ext $name }
            # Barres obliques dans les noms (les boutiques refusent « _locales\fr\… ») et date fixe : paquet reproductible.
            $entry = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $w = $entry.Open(); try { $bytes = [IO.File]::ReadAllBytes($source); $w.Write($bytes, 0, $bytes.Length) } finally { $w.Dispose() }
        }
    } finally { $zip.Dispose(); $stream.Dispose() }
}
$chromeZip = Join-Path $Out "asukey-extension-$Version-chrome.zip"
$firefoxZip = Join-Path $Out "asukey-extension-$Version-firefox.zip"
New-ExtensionZip $chromeZip @{}
New-ExtensionZip $firefoxZip @{ 'manifest.json' = (Join-Path $ext 'manifest.firefox.json') }
$sums = foreach ($z in $chromeZip, $firefoxZip) { "$((Get-FileHash $z -Algorithm SHA256).Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($z))" }
[IO.File]::WriteAllLines((Join-Path $Out 'empreintes.txt'), $sums)

Write-Host ""
Write-Host "Paquets prêts dans $Out :" -ForegroundColor Green
Write-Host "  $([IO.Path]::GetFileName($chromeZip))   → Chrome Web Store (https://chrome.google.com/webstore/devconsole)"
Write-Host "                                         → Edge Add-ons (https://partner.microsoft.com/dashboard/microsoftedge)"
Write-Host "  $([IO.Path]::GetFileName($firefoxZip))  → Firefox (https://addons.mozilla.org/developers/addon/submit/)"
Write-Host "Fiches et justifications à copier : docs\WEBSTORE.md. Une fois publiée, colle l'adresse de chaque page dans"
Write-Host "src\Asukey.Core\Tools\ExtensionStores.cs : « Installer l'extension » ouvrira la boutique."
