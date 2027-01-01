# Fabrique l'installateur Windows d'asukey à distribuer à d'autres personnes (0.0.8).
#
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1            # x64 (PC Intel/AMD)
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Arm64     # x64 + ARM64
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish   # + publie la version sur GitHub (0.1.2)
#
# Mises à jour : le script prépare aussi
#   release\site\              à mettre à la racine de la branche « site » de sierrda-dev/asukey (GitHub Pages) : version.json signé,
#                               asukey.cer, index.html, journal, confidentialité
#   release\github-release\    fichiers de la version GitHub v<version> : l'installateur EXE (seul fichier Windows
#                               public) et le dmg Mac s'il est présent. version.json porte « setup »,
#                               et « mac » s'il y a un dmg, avec les empreintes SHA-256. Le zip n'est plus publié.
#   Bouton Microsoft Store en tête du site, du README du dépôt et des notes : packaging\microsoft-store.txt (ID Store).
# Avec -Publish (GitHub CLI « gh » connecté), les deux sont publiés automatiquement.
# Mac : docs\MAC-PUBLICATION.md (signature Developer ID, notarisation, alignement de version le jour J).
#
# Résultat : release\asukey-<version>-setup.exe, à envoyer tel quel.
# Les fichiers d'installation sont d'abord rassemblés dans un dossier de travail, puis collés dans l'EXE.
# Ce dossier interne contient (rien d'autre, pas de version portable) :
#   Installer asukey.cmd                 lancé par l'EXE : approuve le certificat (une fois) puis installe ou met à jour
#   LISEZ-MOI.txt
#   fichiers\                            paquet MSIX signé (x64, et ARM64 avec -Arm64), certificat public,
#                                        script d'installation, paquets dont asukey dépend s'il y en a
# L'extension de navigateur est livrée dans l'application (menu ⋯ › Installer l'extension de navigateur).
#
# Signature : un certificat auto-signé au nom de l'éditeur (Publisher du manifeste, « CN=sierrda-dev » depuis
# 0.1.6.1, « CN=Erc » avant) est créé une seule fois dans ton magasin Windows (Certificats - Utilisateur actuel ›
# Personnel) et réutilisé à chaque version. Seule la partie publique (asukey.cer) part dans l'installateur ; la clé privée
# reste sur ton PC. Garde-la : les mises à jour doivent être signées par le même éditeur.
#
# Signature des versions (0.1.5) : version.json est signé (version.sig) par la clé ECDSA de ce PC
# (tools\signing-key.ps1 -New la crée une fois). asukey refuse les mises à jour mal signées.
#
# Liste des suffixes publics (0.1.8) : mise à jour automatique avant chaque version (tools\psl\update.ps1), pour
# l'application et l'extension. Sans connexion, la liste déjà intégrée est gardée. -NoPsl pour ne pas la toucher.
param(
    [switch]$Arm64,
    [switch]$Publish,
    [switch]$NoReadyToRun,
    [switch]$NoSmokeTest,
    [switch]$NoPsl,
    [switch]$SansCloud,
    # Chemin du dmg Mac asukey-<version>-mac.dmg (sinon cherche ce seul fichier dans macos\dist).
    [string]$MacDmg = '',
    # Refuse de publier sans dmg Mac (jour de sortie Mac).
    [switch]$RequireMac
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
# Les nouveautés de la version doivent être écrites avant de publier (affichées dans asukey et sur GitHub).
if (-not (Select-String -Path "$root\CHANGELOG.md" -Pattern "^## $([regex]::Escape($version))\b" -Quiet)) {
    throw "CHANGELOG.md n'a pas de section « ## $version » : écris les nouveautés de la version avant de lancer ce script."
}
# Version du paquet MSIX alignée sur Directory.Build.props (0.1.3) : une seule version à changer.
# Version du paquet en 4 chiffres : 0.1.5 → 0.1.5.0 ; un correctif 0.1.5.1 garde son quatrième chiffre (0.1.5.1).
$v4 = if (($version -split '\.').Count -ge 4) { $version } else { "$version.0" }
$manifestPath = "$root\src\Asukey.App\Package.appxmanifest"
$manifestText = [IO.File]::ReadAllText($manifestPath)
$aligned = [regex]::Replace($manifestText, '(<Identity [^>]*Version=")[0-9.]+(")', "`${1}$v4`${2}")
if ($aligned -ne $manifestText) { [IO.File]::WriteAllText($manifestPath, $aligned, (New-Object System.Text.UTF8Encoding $true)); Write-Host "Package.appxmanifest : version $v4" }
# Les autres numéros de version suivent (0.1.6.1) : extensions de navigateur (jusqu'à 4 chiffres) et titre du README. Un test (V0161Tests) vérifie qu'ils restent alignés.
function Set-VersionIn($path, $pattern, $value) {
    $text = [IO.File]::ReadAllText($path)
    $new = [regex]::Replace($text, $pattern, "`${1}$value`${2}", 'Multiline')
    if ($new -ne $text) {
        $bom = [IO.File]::ReadAllBytes($path)[0] -eq 0xEF
        [IO.File]::WriteAllText($path, $new, (New-Object System.Text.UTF8Encoding $bom))
        Write-Host "$([IO.Path]::GetFileName($path)) : version $value"
    }
}
Set-VersionIn "$root\extension\manifest.json" '^(\s*"version":\s*")[0-9.]+(")' $version
Set-VersionIn "$root\extension\manifest.firefox.json" '^(\s*"version":\s*")[0-9.]+(")' $version
Set-VersionIn "$root\README.md" '^(# asukey )[0-9.]+()' $version
if (-not $NoPsl) {
    try {
        $pslChanged = & "$PSScriptRoot\psl\update.ps1"
        if ($pslChanged) { Write-Host "Liste des suffixes publics mise à jour (application et extension)." -ForegroundColor Yellow }
    }
    catch { Write-Warning "Liste des suffixes publics non mise à jour ($($_.Exception.Message)) : la liste intégrée est gardée." }
}
$manifest = [xml](Get-Content $manifestPath)
# Clé de signature des versions : vérifiée avant de compiler, car sa partie publique est intégrée à l'application.
. "$PSScriptRoot\signing-key.ps1"
$signingKey = Assert-CoffreSigningReady
# Identifiants des services cloud (0.2.0) : sans CloudApps.Local.cs, la version publiée n'aurait ni OneDrive ni
# Google Drive. Fichier local de l'éditeur, jamais sur GitHub ni dans les archives.
if (-not $SansCloud -and -not (Test-Path (Join-Path $root 'src\Asukey.Core\Sync\CloudApps.Local.cs'))) {
    throw "src\Asukey.Core\Sync\CloudApps.Local.cs est absent : la synchro OneDrive et Google Drive serait désactivée. Remets ta copie de ce fichier (ou ajoute -SansCloud pour publier sans)."
}
Write-Host "Clé de signature des versions : prête"
. "$PSScriptRoot\release-checks.ps1"
# dmg Mac (facultatif) : contrôlé avant de compiler. Seul asukey-<version>-mac.dmg, construit en mode publication,
# signé et notarisé, est accepté. Sans dmg, version.json n'a pas de champ « mac » : le client Mac n'offre pas de mise à jour.
$macDmgPath = Find-MacDmg -Preferred $MacDmg -Root $root -Version $version
if (-not $macDmgPath -and $RequireMac) {
    throw "Aucun dmg Mac (macos\dist\asukey-$version-mac.dmg ou -MacDmg). Voir docs\MAC-PUBLICATION.md."
}
$publisher = $manifest.Package.Identity.Publisher
$out = Join-Path $root "release"
$payload = Join-Path $out "asukey-$version"
$work = Join-Path $out "_build"

function Step($t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }

# ---------- Outils : MSBuild (Visual Studio) et signtool (SDK Windows) ----------
Step "Recherche des outils"
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw "Visual Studio est introuvable (vswhere.exe absent)." }
$msbuild = & $vswhere -latest -prerelease -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw "MSBuild est introuvable : installe la charge de travail « Développement d'applications WinUI » dans Visual Studio." }
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw "signtool.exe est introuvable : installe le « SDK Windows 11 » depuis Visual Studio Installer." }
Write-Host "MSBuild  : $msbuild"
Write-Host "signtool : $($signtool.FullName)"

# ---------- Certificat de signature (créé une seule fois) ----------
Step "Certificat de signature ($publisher)"
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) -and ($_.EnhancedKeyUsageList.ObjectId -contains '1.3.6.1.5.5.7.3.3') } | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    Write-Host "Création d'un certificat auto-signé (valable 5 ans)…"
    $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -FriendlyName "asukey - signature des paquets" `
        -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(5) `
        -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}
Write-Host "Certificat : $($cert.Thumbprint) (expire le $($cert.NotAfter.ToString('d')))"

# ---------- Paquets MSIX ----------
if ($macDmgPath -and $macDmgPath.StartsWith($out + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Le dmg Mac est dans le dossier release, qui va être vidé : range-le dans macos\dist."
}
# L'identité du Microsoft Store survit au nettoyage (1.0.1).
[void](Move-LegacyStoreIdentity $root)
Clear-ReleaseFolder $out
New-Item -ItemType Directory -Force "$payload\fichiers" | Out-Null
$platforms = @('x64'); if ($Arm64) { $platforms += 'ARM64' }
foreach ($p in $platforms) {
    Step "Paquet MSIX $p"
    $rid = if ($p -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
    & $msbuild "$root\src\Asukey.App\Asukey.App.csproj" /restore /m /v:minimal /nologo `
        /p:Configuration=Release /p:Platform=$p /p:RuntimeIdentifier=$rid `
        /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=SideloadOnly /p:AppxBundle=Never `
        /p:AppxPackageSigningEnabled=false "/p:AppxPackageDir=$work\msix-$p\\" "/p:PublishReadyToRun=$(if ($NoReadyToRun) { 'false' } else { 'true' })"
    if ($LASTEXITCODE -ne 0) { throw "La compilation MSIX $p a échoué (voir les erreurs ci-dessus)." }
    $msix = Get-ChildItem "$work\msix-$p" -Recurse -Filter *.msix | Where-Object { $_.FullName -notmatch '\\Dependencies\\' } | Select-Object -First 1
    if (-not $msix) { throw "Aucun fichier .msix produit pour $p." }
    $dest = "$payload\fichiers\Coffre_${version}_$($p.ToLower()).msix" # nom gardé : les versions jusqu'à 0.2.0 cherchent « Coffre_ » dans l'archive d'installation pour se mettre à jour
    Copy-Item $msix.FullName $dest
    # Paquets dont dépend asukey (VCLibs…), si Visual Studio en a produit : installés avec lui.
    $deps = Get-ChildItem "$work\msix-$p" -Recurse -Include *.appx, *.msix | Where-Object { $_.FullName -match '\\Dependencies\\' -and $_.FullName -match "\\$p\\" }
    if ($deps) { New-Item -ItemType Directory -Force "$payload\fichiers\dependances\$($p.ToLower())" | Out-Null; $deps | Copy-Item -Destination "$payload\fichiers\dependances\$($p.ToLower())" }

    # Signature (horodatée si Internet est disponible, pour rester valable après l'expiration du certificat)
    & $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint /s My /tr http://timestamp.digicert.com /td SHA256 $dest | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Horodatage indisponible : signature sans horodatage." -ForegroundColor Yellow
        & $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint /s My $dest | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "La signature de $dest a échoué." }
    }
}
Export-Certificate -Cert $cert -FilePath "$payload\fichiers\asukey.cer" -Type CERT | Out-Null

# ---------- Lancements de contrôle (0.1.5.2) ----------
# Une compilation de contrôle, jamais publiée ni mise dans l'installateur, doit démarrer avec tes réglages et avec des réglages
# d'apparence variés, sinon rien n'est publié. Chaque lancement crée la fenêtre puis se ferme tout seul.
if (-not $NoSmokeTest) {
    Step "Compilation de contrôle x64"
    # Dossier vidé d'abord : des fichiers d'une compilation précédente (ancien Coffre.exe, ressources .pri) feraient
    # démarrer un mélange de deux versions.
    if (Test-Path "$work\controle") { Remove-Item "$work\controle" -Recurse -Force }
    dotnet publish "$root\src\Asukey.App\Asukey.App.csproj" -c Release -r win-x64 -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=true -o "$work\controle" --nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "La compilation de contrôle a échoué." }
    Step "Lancements de contrôle"
    $smoke = "$work\smoke"
    New-Item -ItemType Directory -Force $smoke | Out-Null
    $mine = @('asukey', 'Coffre') | ForEach-Object { Join-Path $env:LOCALAPPDATA "$_\settings.json" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    $current = $null
    if (Test-Path $mine) {
        $o = Get-Content $mine -Raw -Encoding UTF8 | ConvertFrom-Json
        # Pas de Windows Hello pendant le contrôle (il ouvrirait la fenêtre de Windows Hello).
        foreach ($k in 'helloBlob', 'helloPasswordCheckedAt') { if ($o.PSObject.Properties[$k]) { $o.PSObject.Properties.Remove($k) } }
        $current = $o | ConvertTo-Json -Depth 20
    }
    $cases = [ordered]@{
        'réglages par défaut' = ''
        'tes réglages actuels' = $current
        'apparence sombre, accent violet, zoom 150 %, anglais' = '{"theme":"dark","density":"compact","zoom":150,"accentColor":"#7C3AED","sidebarColor":"#111827","sidebarCategories":true,"sidebarTags":true,"sidebarCounts":true,"language":"en"}'
        'apparence claire, accent orange, zoom 80 %' = '{"theme":"light","density":"comfortable","zoom":80,"accentColor":"#EA580C","sidebarColor":"#F3EDE3","sidebarCounts":true}'
        'réglages invalides' = '{"theme":"bleu","zoom":9999,"accentColor":"rouge","sidebarColor":"#12","density":"x"}'
    }
    $i = 0
    foreach ($case in $cases.GetEnumerator()) {
        $i++
        if ($null -eq $case.Value -and $case.Key -eq 'tes réglages actuels') { Write-Host "  - $($case.Key) : aucun réglage sur ce PC"; continue }
        $file = "$smoke\reglages-$i.json"
        Remove-Item $file -ErrorAction SilentlyContinue
        if ($case.Value) { [IO.File]::WriteAllText($file, $case.Value, (New-Object System.Text.UTF8Encoding $false)) }
        $env:ASUKEY_SETTINGS = $file
        try {
            $p = Start-Process -FilePath "$work\controle\asukey.exe" -ArgumentList '--smoke-test' -PassThru
            $null = $p.Handle   # nécessaire pour lire ExitCode ensuite
            if (-not $p.WaitForExit(90000)) {
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
                $log = @('asukey\asukey.log', 'Coffre\coffre.log') | ForEach-Object { Join-Path $env:LOCALAPPDATA $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1
                if (Test-Path $log) { Write-Host "Fin du journal ($log) :" -ForegroundColor Yellow; Get-Content $log -Tail 15 -Encoding UTF8 | ForEach-Object { Write-Host "  $_" } }
                throw "Lancement de contrôle « $($case.Key) » : asukey ne s'est pas fermé au bout de 90 s. Publication annulée."
            }
            if ($p.ExitCode -eq 4) { throw "Lancement de contrôle « $($case.Key) » : l'interface d'asukey s'est bloquée (voir la fin de %LOCALAPPDATA%\asukey\asukey.log). Publication annulée." }
            if ($p.ExitCode -ne 0) {
                throw "Lancement de contrôle « $($case.Key) » : asukey s'est arrêté au démarrage (code $($p.ExitCode)). Détails dans %LOCALAPPDATA%\asukey\asukey.log. Publication annulée."
            }
            Write-Host "  OK : $($case.Key)" -ForegroundColor Green
        }
        finally { Remove-Item Env:ASUKEY_SETTINGS -ErrorAction SilentlyContinue }
    }
}
else {
    Write-Warning "Lancements de contrôle sautés (-NoSmokeTest) : vérifie toi-même que l'application démarre avant de publier."
}

# ---------- Installation et notice ----------
Step "Script d'installation et notice"
Copy-Item "$PSScriptRoot\setup\Install-asukey.ps1" "$payload\fichiers\"
Copy-Item "$PSScriptRoot\setup\Installer asukey.cmd" "$payload\"
(Get-Content "$PSScriptRoot\setup\LISEZ-MOI.txt" -Raw -Encoding UTF8).Replace('{{VERSION}}', $version) | Set-Content "$payload\LISEZ-MOI.txt" -Encoding UTF8

# Installateur EXE : seul fichier Windows public. L'archive est fabriquée seulement à l'intérieur de l'EXE.
Step "Installateur EXE"
& "$PSScriptRoot\setup\Make-SetupExe.ps1" -SourceDir $payload -OutFile "$out\asukey-$version-setup.exe" -Version $version -CertThumbprint $cert.Thumbprint | Out-Null
if (-not (Test-Path "$out\asukey-$version-setup.exe")) { throw "L'installateur EXE n'a pas été produit." }

# ---------- Mises à jour : site (GitHub Pages) et fichiers de la version GitHub (0.1.2) ----------
Step "Site des mises à jour"
$repo = 'sierrda-dev/asukey'
$siteBranch = 'site'   # GitHub Pages sert cette branche ; main contient le code
$siteUrl = 'https://sierrda-dev.github.io/asukey'
$releaseUrl = "https://github.com/$repo/releases/download/v$version"
$site = Join-Path $out 'site'
$assets = Join-Path $out 'github-release'
New-Item -ItemType Directory -Force $site, $assets | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding $false

# Installateur Windows : seul fichier public, téléchargé par les versions qui lisent « setup ».
Copy-Item "$out\asukey-$version-setup.exe" $assets

$macAssetName = $null
if ($macDmgPath) {
    $macAssetName = Get-MacDmgName $version
    Copy-Item -LiteralPath $macDmgPath -Destination (Join-Path $assets $macAssetName) -Force
    # Contrôle refait sur la copie publiée, au cas où le fichier aurait changé pendant la compilation.
    Assert-MacDmgSigned (Join-Path $assets $macAssetName) $version
    Write-Host "dmg Mac joint : $macAssetName" -ForegroundColor Green
} else {
    Write-Warning "Pas de dmg Mac : version.json sans champ « mac » (le site n'affiche pas de lien macOS pour cette version). Pour l'exiger : -RequireMac."
}

# Microsoft Store (0.1.9) : installation conseillée en premier, quand l'identifiant est renseigné.
$storeId = (Get-Content "$root\packaging\microsoft-store.txt" -Encoding UTF8 | Where-Object { $_ -and -not $_.StartsWith('#') } | Select-Object -First 1)
$storeUrl = if ($storeId) { "https://apps.microsoft.com/detail/$($storeId.Trim())" } else { '' }
if (-not $storeUrl) { Write-Warning "packaging\microsoft-store.txt vide : pas de bouton Microsoft Store sur le site ni dans les notes." }
Copy-Item "$payload\fichiers\asukey.cer" $site
Copy-Item "$payload\fichiers\asukey.cer" (Join-Path $site 'Coffre.cer') # ancien nom : liens déjà publiés

# Nouveautés : les points de la section de cette version dans CHANGELOG.md.
# Texte entier : plus de coupe à 280 caractères (la page et version.json gardaient « … »).
# Dans version.json, un lien Markdown devient « libellé (adresse) » : l'app affiche du texte brut.
# Sur la page, le même lien devient un vrai lien HTML.
function Note-Plain([string]$t) {
    return [regex]::Replace($t, '\[([^\]]+)\]\((https://[^\s)]+)\)', '$1 ($2)')
}
function Note-Html([string]$t) {
    $rx = [regex]'\[([^\]]+)\]\((https://[^\s)]+)\)'
    $out = New-Object System.Text.StringBuilder
    $i = 0
    foreach ($m in $rx.Matches($t)) {
        [void]$out.Append([Net.WebUtility]::HtmlEncode($t.Substring($i, $m.Index - $i)))
        $href = [Net.WebUtility]::HtmlEncode($m.Groups[2].Value)
        $label = [Net.WebUtility]::HtmlEncode($m.Groups[1].Value)
        [void]$out.Append('<a href="' + $href + '">' + $label + '</a>')
        $i = $m.Index + $m.Length
    }
    [void]$out.Append([Net.WebUtility]::HtmlEncode($t.Substring($i)))
    return $out.ToString()
}
$notes = @(); $noteRaws = @(); $inSection = $false
foreach ($line in (Get-Content "$root\CHANGELOG.md" -Encoding UTF8)) {
    if ($line -match '^## ') { if ($inSection) { break }; $inSection = $line -match "^## $([regex]::Escape($version))\b"; continue }
    if ($inSection -and $line -match '^- (.+)$') {
        $t = ($Matches[1] -replace '\*\*|`', '').Trim()
        $noteRaws += $t
        $notes += (Note-Plain $t)
    }
}
# Section complète du journal (avec les sous-points), pour la version GitHub et le README du site.
$section = @(); $inSection = $false
foreach ($line in (Get-Content "$root\CHANGELOG.md" -Encoding UTF8)) {
    if ($line -match '^## ') { if ($inSection) { break }; $inSection = $line -match "^## $([regex]::Escape($version))\b"; continue }
    if ($inSection) { $section += $line }
}
$sectionMd = ($section -join "`n").Trim()
if (-not $sectionMd) { throw "CHANGELOG.md n'a pas de section « ## $version » : écris les nouveautés avant de publier." }
$info = [ordered]@{
    version = $version; date = (Get-Date -Format 'yyyy-MM-dd'); notes = $notes
    setup = "$releaseUrl/asukey-$version-setup.exe"; download = "https://github.com/$repo/releases/latest"; minimum = ''
}
$macSectionMd = ''
if ($macAssetName) {
    $info.mac = "$releaseUrl/$macAssetName"
    # Nouveautés propres au Mac (1.0.1), signées avec le reste. Sans elles, le Mac affiche « notes ».
    $macSection = Get-ReleaseSection "$root\macos\NOTES-VERSION-MAC.md" $version
    $macNotes = Get-ReleaseNotes $macSection
    if ($macNotes.Count) {
        $info.macNotes = [string[]]$macNotes
        $macSectionMd = ($macSection -join "`n").Trim()
    }
    else { Write-Warning "macos\NOTES-VERSION-MAC.md n'a pas de section « ## $version » : le Mac affichera les nouveautés de CHANGELOG.md." }
}
# Empreinte SHA-256 de chaque fichier publié (0.1.5) : couverte par la signature.
$hashes = [ordered]@{}
Get-ChildItem $assets | Sort-Object Name | ForEach-Object { $hashes[$_.Name] = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower() }
$info.sha256 = $hashes
# Fins de ligne LF : Windows PowerShell écrit des CRLF, que Git convertirait en LF à l'envoi du site ; la signature
# porterait alors sur d'autres octets que ceux servis par GitHub Pages (correctif 0.1.5.1).
$versionBytes = $utf8.GetBytes((($info | ConvertTo-Json -Depth 3) -replace "`r`n", "`n"))
# Le site n'affiche le lien Mac que si « mac » et son empreinte désignent asukey-<version>-mac.dmg.
Assert-MacManifest ($utf8.GetString($versionBytes) | ConvertFrom-Json) $repo
[IO.File]::WriteAllBytes("$site\version.json", $versionBytes)
# Signature des octets exacts de version.json (0.1.5).
$signature = New-CoffreSignature $signingKey $versionBytes
if (-not $signingKey.VerifyData($versionBytes, [Convert]::FromBase64String($signature), [System.Security.Cryptography.HashAlgorithmName]::SHA256)) { throw "La signature de version.json n'a pas pu être vérifiée." }
[IO.File]::WriteAllText("$site\version.sig", $signature, $utf8)
Write-Host "version.json signé (version.sig)"
$notesHtml = ($noteRaws | ForEach-Object { '<li>' + (Note-Html $_) + '</li>' }) -join "`n"
$page = Get-Content "$root\packaging\index.html" -Raw -Encoding UTF8
$storeHtml = if ($storeUrl) { "<a class=""btn"" href=""$storeUrl"">Installer depuis le Microsoft Store</a>" } else { '' }
$macHtml = if ($macAssetName) { "<a class=""btn alt"" href=""$releaseUrl/$macAssetName"">Télécharger pour macOS</a>" } else { '' }
# Validation Google Search Console (branding de l'application Google Drive) : packaging\google-site-verification.txt.
$google = Get-Content "$root\packaging\google-site-verification.txt" -Encoding UTF8 | Where-Object { $_ -and -not $_.StartsWith('#') } | Select-Object -First 1
$googleHtml = if ($google) { "<meta name=""google-site-verification"" content=""$([Net.WebUtility]::HtmlEncode($google.Trim()))"">`n" } else { '' }
$page = $page.Replace('{{VERSION}}', $version).Replace('{{RELEASE}}', $releaseUrl).Replace('{{NOTES}}', $notesHtml).Replace('{{STORE}}', $storeHtml).Replace('{{MAC}}', $macHtml).Replace('{{GOOGLE}}', $googleHtml)
[IO.File]::WriteAllText("$site\index.html", $page, $utf8)
[IO.File]::WriteAllText("$site\.nojekyll", '', $utf8)
# Git ne doit modifier aucun fichier du site (fins de ligne) : version.json est servi tel qu'il a été signé.
[IO.File]::WriteAllText("$site\.gitattributes", "* -text`n", $utf8)
# Page d'accueil du dépôt GitHub et journal complet (0.1.3).
Copy-Item "$root\CHANGELOG.md" "$site\CHANGELOG.md"
Copy-Item "$root\packaging\confidentialite.html" "$site\confidentialite.html"   # adresse demandée par le Microsoft Store
Copy-Item "$root\CONDITIONS.md" "$site\CONDITIONS.md"   # lien « Conditions d'utilisation » de Réglages › À propos (0.1.6)
$readme = Get-Content "$root\packaging\README-depot.md" -Raw -Encoding UTF8
$macReadme = if ($macAssetName) { "- **macOS** : [asukey $version pour Mac]($releaseUrl/$macAssetName) (`.dmg` notarisé, macOS 13 ou plus récent)" } else { '' }
$macNotesMd = if ($macSectionMd) { "## Nouveautés sur Mac`n`n$macSectionMd" } else { '' }
$macInstall = if ($macAssetName) { "## Installer sur Mac`n`n1. Télécharge ``$macAssetName`` depuis la [page de téléchargement]($siteUrl), ou depuis la [dernière version](https://github.com/$repo/releases/latest).`n2. Ouvre ce fichier et glisse asukey dans Applications.`n3. Crée ton coffre, ou ouvre celui de ton PC.`n`nIl faut macOS 13 ou plus récent, sur Apple Silicon ou Intel. asukey te propose ensuite chaque nouvelle version." } else { '' }
$macSecurity = if ($macAssetName) { "La version Mac est signée et notarisée par Apple.`n`n" } else { '' }
$readme = $readme.Replace('{{MACNOTES}}', $macNotesMd).Replace('{{PLATFORMS}}', $(if ($macAssetName) { ' et macOS' } else { '' })).Replace('{{MACINSTALL}}', $macInstall).Replace('{{MACSECURITY}}', $macSecurity)
$readme = $readme.Replace('{{VERSION}}', $version).Replace('{{DATE}}', (Get-Date -Format 'd MMMM yyyy')).Replace('{{SITE}}', $siteUrl).Replace('{{RELEASE}}', $releaseUrl).Replace('{{REPO}}', $repo).Replace('{{NOTES}}', $sectionMd).Replace('{{STORE}}', $(if ($storeUrl) { "- **Installer** : [Microsoft Store]($storeUrl) (conseillé : mises à jour automatiques)" } else { '' })).Replace('{{MAC}}', $macReadme)
[IO.File]::WriteAllText("$site\README.md", $readme, $utf8)

if ($Publish) {
    Step "Publication sur GitHub ($repo)"
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "GitHub CLI introuvable : winget install GitHub.cli, puis gh auth login." }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "Git introuvable : winget install Git.Git." }
    # Avant de créer la version : la branche du site doit exister, sinon les apps installées ne verraient rien.
    git ls-remote --exit-code --heads "https://github.com/$repo.git" "refs/heads/$siteBranch" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "La branche « $siteBranch » de $repo est introuvable : rien n'a été publié." }
    # Notes de la version GitHub : nouveautés complètes, installation, empreintes des fichiers.
    $sums = (Get-ChildItem $assets | ForEach-Object { "| ``$($_.Name)`` | ``$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())`` |" }) -join "`n"
    $body = @"
$sectionMd
$(if ($macNotesMd) { "`n$macNotesMd`n" })
## Installer ou mettre à jour

$(if ($storeUrl) { "- **Conseillé : [Microsoft Store]($storeUrl)**. Aucun avertissement de Windows, mises à jour automatiques.`n" })- **asukey déjà installé** (version qui lit l'installateur) : asukey te propose cette version tout seul (au déverrouillage, une fois par jour), ou Réglages › À propos › **Rechercher une mise à jour**. Il télécharge **asukey-$version-setup.exe** et vérifie l'empreinte signée.
- **Première installation** : télécharge **asukey-$version-setup.exe**, puis double-clic. Windows peut demander d'approuver l'éditeur : réponds **Oui**, une seule fois. Ton coffre et tes réglages sont conservés.
- **asukey 0.4.2 déjà installé hors du Microsoft Store** : cette copie ne sait lire que l'ancien fichier zip. Elle ne pourra plus se mettre à jour toute seule. Ton coffre n'est pas effacé. Télécharge **asukey-$version-setup.exe** sur $siteUrl, double-clique dessus, et réponds **Oui** si Windows le demande.
$(if ($macAssetName) { "- **macOS** : télécharge **$macAssetName**, ouvre le disque, glisse asukey dans Applications. Déjà installé : asukey sur Mac propose aussi la mise à jour (empreinte SHA-256 vérifiée).`n" })
Page de téléchargement : $siteUrl · Journal de toutes les versions : https://github.com/$repo/blob/main/CHANGELOG.md

## Empreintes SHA-256

| Fichier | SHA-256 |
|---|---|
$sums

Annonce de version signée (``version.sig``, ECDSA P-256) : asukey 0.1.5 et plus récent refuse toute mise à jour dont la signature ne correspond pas. Paquets signés par le certificat ``$publisher`` ([asukey.cer]($siteUrl/asukey.cer)) : Windows refuse une mise à jour signée par un autre.
"@
    $notesFile = Join-Path $work 'notes.md'
    [IO.File]::WriteAllText($notesFile, $body, $utf8)
    # Version déjà créée (publication interrompue) : on remplace ses fichiers au lieu d'échouer.
    # « release not found » arrive sur la sortie d'erreur : on l'avale sans arrêter le script.
    $previousPreference = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    gh release view "v$version" --repo $repo 2>&1 | Out-Null
    $releaseExists = $LASTEXITCODE -eq 0
    $ErrorActionPreference = $previousPreference
    if ($releaseExists) {
        Write-Host "La version v$version existe déjà : remplacement de ses fichiers."
        gh release upload "v$version" (Get-ChildItem $assets).FullName --repo $repo --clobber
        if ($LASTEXITCODE -eq 0) { gh release edit "v$version" --repo $repo --title "asukey $version" --notes-file $notesFile }
    } else {
        gh release create "v$version" (Get-ChildItem $assets).FullName --repo $repo --title "asukey $version" --notes-file $notesFile --latest
    }
    if ($LASTEXITCODE -ne 0) { throw "La publication de la version GitHub a échoué (voir le message ci-dessus)." }
    Write-Host "Version GitHub v$version publiée." -ForegroundColor Green
    $pages = Join-Path $work 'pages'
    gh auth setup-git | Out-Null   # git utilise la connexion de gh pour envoyer le site
    git clone --depth 1 --branch $siteBranch "https://github.com/$repo.git" $pages
    if ($LASTEXITCODE -ne 0) { throw "Impossible de cloner la branche $siteBranch de $repo." }
    # La branche contient aussi la refonte du site (styles, images, polices, 404…) : rien n'y est supprimé (1.0.1).
    # Les pages déjà en ligne sont gardées, seuls leurs liens vers l'installateur passent à cette version.
    # Les pages de packaging\ ne servent que si le dépôt n'en a pas.
    $ownPages = 'index.html', 'confidentialite.html'
    Get-ChildItem $site -Force | Where-Object { $ownPages -notcontains $_.Name -or -not (Test-Path (Join-Path $pages $_.Name)) } |
        Copy-Item -Destination $pages -Recurse -Force
    $homePage = Join-Path $pages 'index.html'
    $html = [IO.File]::ReadAllText($homePage)
    $html = [regex]::Replace($html, "(github\.com/$([regex]::Escape($repo))/releases/download/)v[0-9.]+/asukey-[0-9.]+-setup\.exe", "`${1}v$version/asukey-$version-setup.exe")
    $html = [regex]::Replace($html, 'asukey-[0-9]+(?:\.[0-9]+)+-setup\.exe', "asukey-$version-setup.exe")
    if ($macAssetName) {
        $html = Update-MacLinks $html $repo $version
        if (-not (Test-MacLink $html "$releaseUrl/$macAssetName")) { Write-Warning "La page d'accueil du site ne propose pas $macAssetName : vérifie index.html du dépôt $repo." }
        foreach ($other in Get-ChildItem -LiteralPath $pages -Filter '*.html' -File | Where-Object { $_.Name -ne 'index.html' }) {
            $before = [IO.File]::ReadAllText($other.FullName)
            $after = Update-MacLinks $before $repo $version
            if ($after -cne $before) { [IO.File]::WriteAllText($other.FullName, $after, $utf8) }
        }
    }
    elseif ($html -match 'asukey-[0-9.]+-mac\.dmg') { Write-Warning "La page d'accueil du site garde son lien Mac précédent : cette version n'a pas de dmg Mac." }
    [IO.File]::WriteAllText($homePage, $html, $utf8)
    if (-not $html.Contains("$releaseUrl/asukey-$version-setup.exe")) { Write-Warning "La page d'accueil du site ne propose pas asukey-$version-setup.exe : vérifie ses liens de téléchargement." }
    Copy-Item "$site\.nojekyll" $pages -Force
    Copy-Item "$site\.gitattributes" $pages -Force
    git -C $pages config core.autocrlf false   # aucune conversion des fins de ligne (signature de version.json)
    # Identité du commit : ton compte GitHub (adresse « noreply », ton e-mail n'est pas publié).
    $login = gh api user --jq .login
    git -C $pages config user.name $login
    git -C $pages config user.email "$login@users.noreply.github.com"
    git -C $pages add -A
    git -C $pages commit -m "asukey $version"
    git -C $pages push origin "HEAD:$siteBranch"
    if ($LASTEXITCODE -ne 0) { throw "L'envoi du site a échoué (voir le message de git ci-dessus)." }
    Write-Host "Publié : $siteUrl (les utilisateurs verront la mise à jour d'ici quelques minutes)" -ForegroundColor Green
    Write-Host "Dans 5 minutes, vérifie ce qui est en ligne : powershell -ExecutionPolicy Bypass -File tools\verifier-publication.ps1" -ForegroundColor Cyan
}
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue

# Paquets de l'extension pour les boutiques des navigateurs (0.1.8) : release\boutiques\, voir docs\WEBSTORE.md.
try { & "$PSScriptRoot\webstore.ps1" -Version $version -Out (Join-Path $out 'boutiques') | Out-Null; Write-Host "Extension pour les boutiques : $out\boutiques" }
catch { Write-Warning "Paquets de l'extension non créés : $($_.Exception.Message)" }

Write-Host ""
if (Test-Path "$out\asukey-$version-setup.exe") {
    Write-Host "Installateur EXE prêt : $out\asukey-$version-setup.exe" -ForegroundColor Green
    Write-Host "Fichier public : double-clic sur l'EXE. Le zip n'est plus proposé au téléchargement."
}
if ($macAssetName) { Write-Host "dmg Mac prêt : $assets\$macAssetName" -ForegroundColor Green }
if (-not $Publish) {
    Write-Host ""
    Write-Host "Mises à jour : crée sur GitHub une version « v$version » avec les fichiers de release\github-release," -ForegroundColor Yellow
    Write-Host "puis dépose le contenu de release\site à la racine de la branche $siteBranch (ou relance avec -Publish)." -ForegroundColor Yellow
}
Start-Process explorer.exe $out
