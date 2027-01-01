# Ajoute la version Mac à une version déjà publiée pour Windows (1.0.1), sans reconstruire ni remplacer
# l'installateur : release.ps1 -Publish referait l'EXE, dont l'empreinte ne serait plus celle déjà en ligne.
#
#   powershell -ExecutionPolicy Bypass -File tools\publier-mac.ps1            (contrôles seulement, rien n'est envoyé)
#   powershell -ExecutionPolicy Bypass -File tools\publier-mac.ps1 -Publish
#
# Le dmg signé et notarisé vient du workflow « DMG macOS » : macos\dist\asukey-<version>-mac.dmg, ou -MacDmg <chemin>.
# Le script le contrôle, reprend le version.json en ligne (signature vérifiée), y ajoute « mac », « macNotes » et
# l'empreinte du dmg, signe avec la clé de ce PC, envoie le dmg sur la version GitHub, puis le site.
param([string]$MacDmg, [switch]$Publish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$repo = 'sierrda-dev/asukey'
$siteBranch = 'site'   # GitHub Pages sert cette branche ; main contient le code
$siteUrl = 'https://sierrda-dev.github.io/asukey'
$utf8 = New-Object System.Text.UTF8Encoding($false)
. "$PSScriptRoot\signing-key.ps1"
. "$PSScriptRoot\release-checks.ps1"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$version = ([xml][IO.File]::ReadAllText("$root\Directory.Build.props")).SelectSingleNode('//Version').InnerText.Trim()
$name = Get-MacDmgName $version
$releaseUrl = "https://github.com/$repo/releases/download/v$version"
$dmg = Find-MacDmg -Preferred $MacDmg -Root $root -Version $version
if (-not $dmg) { throw "Aucun $name dans macos\dist : télécharge l'artefact du workflow « DMG macOS »." }
$dmgHash = (Get-FileHash -LiteralPath $dmg -Algorithm SHA256).Hash.ToLower()
Write-Host "dmg Mac : signature Developer ID et ticket d'Apple présents ($name, $dmgHash)" -ForegroundColor Green
$signingKey = Assert-CoffreSigningReady

# ---------- Annonce en ligne : elle doit être signée par notre clé et porter cette version ----------
Add-Type -AssemblyName System.Net.Http
$http = New-Object System.Net.Http.HttpClient
$tick = [DateTime]::UtcNow.Ticks
$online = $http.GetByteArrayAsync("$siteUrl/version.json?t=$tick").GetAwaiter().GetResult()
$onlineSig = [Convert]::FromBase64String($http.GetStringAsync("$siteUrl/version.sig?t=$tick").GetAwaiter().GetResult().Trim())
$sha = [System.Security.Cryptography.HashAlgorithmName]::SHA256
if (-not $signingKey.VerifyData($online, $onlineSig, $sha)) { throw "ALERTE : le version.json en ligne n'est pas signé par ta clé. Rien n'a été envoyé." }
$old = $utf8.GetString($online) | ConvertFrom-Json
if ($old.version -cne $version) { throw "Le site annonce $($old.version), ce dépôt porte $version : publie d'abord Windows avec release.ps1." }

$macSection = Get-ReleaseSection "$root\macos\NOTES-VERSION-MAC.md" $version
$macNotes = Get-ReleaseNotes $macSection
if (-not $macNotes.Count) { throw "macos\NOTES-VERSION-MAC.md n'a pas de section « ## $version »." }
$macSectionMd = ($macSection -join "`n").Trim()

# Tout ce qui est en ligne pour Windows est repris tel quel.
$info = [ordered]@{}
foreach ($p in $old.PSObject.Properties) { if ('mac', 'macNotes', 'sha256' -cnotcontains $p.Name) { $info[$p.Name] = $p.Value } }
$info.notes = [string[]]$old.notes
$info.mac = "$releaseUrl/$name"
$info.macNotes = [string[]]$macNotes
$hashes = [ordered]@{}
foreach ($p in $old.sha256.PSObject.Properties) { if ($p.Name -cne $name) { $hashes[$p.Name] = $p.Value } }
$hashes[$name] = $dmgHash
$info.sha256 = $hashes
$bytes = $utf8.GetBytes((($info | ConvertTo-Json -Depth 3) -replace "`r`n", "`n"))
$check = $utf8.GetString($bytes) | ConvertFrom-Json
Assert-MacManifest $check $repo
foreach ($field in 'version', 'date', 'setup', 'download', 'minimum') { if ($check.$field -cne $old.$field) { throw "Le champ « $field » de version.json a changé." } }
if ((@($check.notes) -join "`n") -cne (@($old.notes) -join "`n")) { throw "Les nouveautés Windows de version.json ont changé." }
foreach ($p in $old.sha256.PSObject.Properties) { if ($p.Name -cne $name -and $check.sha256.($p.Name) -cne $p.Value) { throw "L'empreinte de $($p.Name) a changé." } }
$signature = New-CoffreSignature $signingKey $bytes
if (-not $signingKey.VerifyData($bytes, [Convert]::FromBase64String($signature), $sha)) { throw "La signature de version.json n'a pas pu être vérifiée." }
Write-Host "version.json : Windows inchangé, Mac ajouté ($($macNotes.Count) nouveautés), signé." -ForegroundColor Green
if (-not $Publish) { Write-Host "Contrôles terminés, rien n'a été envoyé. Pour publier : -Publish." -ForegroundColor Yellow; return }

foreach ($tool in 'gh', 'git') { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool est introuvable sur ce PC." } }
$work = Join-Path ([IO.Path]::GetTempPath()) "asukey-mac-$([Guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
# git et gh écrivent leur progression sur la sortie d'erreur : seul leur code de sortie compte.
$ErrorActionPreference = 'Continue'
try {
    # ---------- Site préparé avant tout envoi ----------
    $pages = Join-Path $work 'pages'
    gh auth setup-git | Out-Null
    git -c core.autocrlf=false clone --depth 1 --branch $siteBranch "https://github.com/$repo.git" $pages
    if ($LASTEXITCODE -ne 0) { throw "Impossible de cloner la branche $siteBranch de $repo." }
    git -C $pages config core.autocrlf false
    [IO.File]::WriteAllBytes("$pages\version.json", $bytes)
    [IO.File]::WriteAllText("$pages\version.sig", $signature, $utf8)
    foreach ($page in Get-ChildItem -LiteralPath $pages -Filter '*.html' -File) {
        $before = [IO.File]::ReadAllText($page.FullName)
        $after = Update-MacLinks $before $repo $version
        if ($after -cne $before) { [IO.File]::WriteAllText($page.FullName, $after, $utf8) }
        if ($page.Name -eq 'index.html' -and -not (Test-MacLink $after "$releaseUrl/$name")) { Write-Warning "La page d'accueil du site ne propose pas $name." }
    }
    # Page d'accueil du dépôt : mêmes textes que release.ps1.
    $readmePath = "$pages\README.md"
    $readme = [IO.File]::ReadAllText($readmePath)
    if (-not $readme.Contains($name)) {
        $line = "- **macOS** : [asukey $version pour Mac]($releaseUrl/$name) (``.dmg`` notarisé, macOS 13 ou plus récent)`n"
        $install = "## Installer sur Mac`n`n1. Télécharge ``$name`` depuis la [page de téléchargement]($siteUrl), ou depuis la [dernière version](https://github.com/$repo/releases/latest).`n2. Ouvre ce fichier et glisse asukey dans Applications.`n3. Crée ton coffre, ou ouvre celui de ton PC.`n`nIl faut macOS 13 ou plus récent, sur Apple Silicon ou Intel. asukey te propose ensuite chaque nouvelle version.`n`n"
        $edits = @(
            @('pour Windows 11.', 'pour Windows 11 et macOS.'),
            @("- **Télécharger l’installateur**", "$line- **Télécharger l’installateur**"),
            @('## Installer sous Windows', "## Nouveautés sur Mac`n`n$macSectionMd`n`n## Installer sous Windows"),
            @('## Et sur iPhone', "$install## Et sur iPhone"),
            @('Le site ne reçoit rien de ton coffre.', "La version Mac est signée et notarisée par Apple.`n`nLe site ne reçoit rien de ton coffre.")
        )
        foreach ($e in $edits) {
            $at = $readme.IndexOf($e[0], [StringComparison]::Ordinal)
            if ($at -lt 0) { Write-Warning "README du site : « $($e[0]) » introuvable, passage non ajouté."; continue }
            $readme = $readme.Substring(0, $at) + $e[1] + $readme.Substring($at + $e[0].Length)
        }
        [IO.File]::WriteAllText($readmePath, $readme, $utf8)
    }
    $login = gh api user --jq .login
    if ($LASTEXITCODE -ne 0 -or -not $login) { throw "gh n'est pas connecté : gh auth login." }
    git -C $pages config user.name $login
    git -C $pages config user.email "$login@users.noreply.github.com"
    git -C $pages add -A
    git -C $pages commit -q -m "asukey $version pour Mac"
    if ($LASTEXITCODE -ne 0) { throw "Rien à envoyer sur le site, ou commit refusé." }
    git -C $pages show --stat --format=%s HEAD

    # ---------- Envoi : le dmg d'abord, l'annonce ensuite ----------
    gh release upload "v$version" $dmg --repo $repo --clobber
    if ($LASTEXITCODE -ne 0) { throw "L'envoi du dmg a échoué. Le site n'a pas été touché." }
    $served = Join-Path $work 'verif'
    gh release download "v$version" --repo $repo --pattern $name --dir $served
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath (Join-Path $served $name) -Algorithm SHA256).Hash.ToLower() -cne $dmgHash) { throw "Le dmg en ligne ne correspond pas au fichier envoyé. Le site n'a pas été touché." }
    git -C $pages push origin "HEAD:$siteBranch"
    if ($LASTEXITCODE -ne 0) { throw "L'envoi du site a échoué. Relance ce script : le dmg sera simplement remplacé par lui-même." }

    # ---------- Notes de la version GitHub ----------
    # Lues par HttpClient : la sortie de gh passerait par l'encodage de la console et perdrait les accents.
    $http.DefaultRequestHeaders.UserAgent.ParseAdd('asukey-release')
    $body = ($http.GetStringAsync("https://api.github.com/repos/$repo/releases/tags/v$version").GetAwaiter().GetResult() | ConvertFrom-Json).body.Replace("`r`n", "`n")
    if (-not $body.Contains($name)) {
        $install = '## Installer ou mettre à jour'
        $body = $body.Replace($install, "## Nouveautés sur Mac`n`n$macSectionMd`n`n$install")
        $body = $body.Replace("Page de téléchargement :", "- **macOS** : télécharge **$name**, ouvre le disque, glisse asukey dans Applications.`n`nPage de téléchargement :")
        $body = $body.Replace("|---|---|`n", "|---|---|`n| ``$name`` | ``$dmgHash`` |`n")
        $notesFile = Join-Path $work 'notes.md'
        [IO.File]::WriteAllText($notesFile, $body, $utf8)
        gh release edit "v$version" --repo $repo --notes-file $notesFile
        if ($LASTEXITCODE -ne 0) { Write-Warning "Les notes de la version GitHub n'ont pas été complétées." }
    }
    Write-Host "asukey $version pour Mac est publié. Dans 5 minutes : powershell -ExecutionPolicy Bypass -File tools\verifier-publication.ps1" -ForegroundColor Green
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
