# Contrôles communs de la publication (1.0.1), chargés par release.ps1, store.ps1 et verifier-publication.ps1.
# Aucun effet au chargement. Testés par tools\release-checks-selftest.ps1.

# ---------- Identité du Microsoft Store ----------
# Rangée hors de release\, que release.ps1 vide à chaque version, à côté de la clé de signature des versions.
function Get-StoreIdentityPath {
    if (-not $env:APPDATA) { throw "APPDATA est introuvable : impossible de ranger l'identité du Store." }
    return [IO.Path]::Combine($env:APPDATA, 'Coffre-publication', 'store-identite.json')
}

# Reprend l'ancien release\store-identite.json s'il n'y a pas encore d'identité au nouvel emplacement.
function Move-LegacyStoreIdentity([string]$Root) {
    $path = Get-StoreIdentityPath
    $legacy = [IO.Path]::Combine($Root, 'release', 'store-identite.json')
    if ((Test-Path -LiteralPath $legacy -PathType Leaf) -and -not (Test-Path -LiteralPath $path)) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        $tmp = "$path.tmp"
        [IO.File]::Copy($legacy, $tmp, $true)
        [IO.File]::Move($tmp, $path)
        Write-Host "Identité du Store reprise dans $path"
    }
    return $path
}

# Vide release\ sans jamais effacer l'identité du Store qui s'y trouverait encore.
function Clear-ReleaseFolder([string]$Folder) {
    if (-not (Test-Path -LiteralPath $Folder)) { return }
    Get-ChildItem -LiteralPath $Folder -Force | Where-Object { $_.Name -ne 'store-identite.json' } |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }
}

# ---------- dmg Mac ----------
function Get-MacDmgName([string]$Version) { return "asukey-$Version-mac.dmg" }

function Read-BigEndian([byte[]]$Bytes, [int]$Offset, [int]$Count) {
    [long]$v = 0
    for ($i = 0; $i -lt $Count; $i++) { $v = ($v -shl 8) -bor [long]$Bytes[$Offset + $i] }
    return $v
}

function Read-CString([byte[]]$Bytes, [int]$Offset, [int]$Limit) {
    if ($Offset -le 0 -or $Offset -ge $Limit) { return '' }
    $end = $Offset
    while ($end -lt $Limit -and $Bytes[$end] -ne 0) { $end++ }
    return [Text.Encoding]::UTF8.GetString($Bytes, $Offset, $end - $Offset)
}

# Lit la signature posée par codesign à la fin du dmg. Seul un dmg construit par
# « macos/scripts/build-app.sh --publication », signé Developer ID et agrafé par Apple est accepté.
function Assert-MacDmgSigned([string]$Path, [string]$Version) {
    $hint = "Construis-le avec macos/scripts/build-app.sh --publication (voir docs\MAC-PUBLICATION.md)."
    $stream = [IO.File]::OpenRead($Path)
    try {
        $length = $stream.Length
        if ($length -lt 1024) { throw "dmg Mac illisible : $Path. $hint" }
        $koly = New-Object byte[] 512
        [void]$stream.Seek($length - 512, 'Begin')
        if ($stream.Read($koly, 0, 512) -ne 512 -or [Text.Encoding]::ASCII.GetString($koly, 0, 4) -ne 'koly') { throw "dmg Mac illisible : $Path. $hint" }
        $offset = Read-BigEndian $koly 0x128 8
        $size = Read-BigEndian $koly 0x130 8
        if ($offset -le 0 -or $size -le 12) { throw "dmg Mac non signé (version d'essai) : $Path. $hint" }
        if ($size -gt 4MB -or $offset -gt ($length - 512 - $size)) { throw "Signature du dmg Mac illisible : $Path. $hint" }
        $sig = New-Object byte[] ([int]$size)
        [void]$stream.Seek($offset, 'Begin')
        $read = 0
        while ($read -lt $size) {
            $n = $stream.Read($sig, $read, [int]$size - $read)
            if ($n -le 0) { throw "Signature du dmg Mac illisible : $Path. $hint" }
            $read += $n
        }
    }
    finally { $stream.Dispose() }

    if ((Read-BigEndian $sig 0 4) -ne 0xFADE0CC0L) { throw "Signature du dmg Mac illisible : $Path. $hint" }
    $count = Read-BigEndian $sig 8 4
    if ($count -lt 1 -or $count -gt 32 -or (12 + 8 * $count) -gt $size) { throw "Signature du dmg Mac illisible : $Path. $hint" }
    $identifier = $null; $team = ''; $adhoc = $false; $developer = $false; $ticket = $false
    for ($i = 0; $i -lt $count; $i++) {
        $slot = Read-BigEndian $sig (12 + 8 * $i) 4
        $at = [int](Read-BigEndian $sig (16 + 8 * $i) 4)
        if ($at -lt 12 -or $at -gt $size - 8) { throw "Signature du dmg Mac illisible : $Path. $hint" }
        $magic = Read-BigEndian $sig $at 4
        $len = Read-BigEndian $sig ($at + 4) 4
        if ($len -lt 8 -or $len -gt $size - $at) { throw "Signature du dmg Mac illisible : $Path. $hint" }
        $limit = [int]($at + $len)
        if ($slot -eq 0 -and $magic -eq 0xFADE0C02L -and $len -ge 52) {
            $format = Read-BigEndian $sig ($at + 8) 4
            $flags = Read-BigEndian $sig ($at + 12) 4
            $adhoc = ($flags -band 2) -ne 0
            $idAt = Read-BigEndian $sig ($at + 20) 4
            if ($idAt -lt $len) { $identifier = Read-CString $sig ([int]($at + $idAt)) $limit }
            if ($format -ge 0x20200) {
                $teamAt = Read-BigEndian $sig ($at + 48) 4
                if ($teamAt -gt 0 -and $teamAt -lt $len) { $team = Read-CString $sig ([int]($at + $teamAt)) $limit }
            }
        }
        elseif ($slot -eq 0x10000 -and $magic -eq 0xFADE0B01L -and $len -gt 8) {
            $developer = [Text.Encoding]::ASCII.GetString($sig, $at + 8, [int]$len - 8).Contains('Developer ID Application')
        }
        elseif ($slot -eq 0x10002 -and $magic -eq 0xFADE0B01L -and $len -gt 8) { $ticket = $true }
    }
    if (-not $identifier -or $adhoc -or -not $team -or -not $developer) { throw "dmg Mac sans signature Developer ID (version d'essai) : $Path. $hint" }
    $expected = "asukey-$Version-mac-publication"
    if ($identifier -cne $expected) { throw "Ce dmg Mac n'a pas été construit en mode publication pour la $Version (signature « $identifier »). $hint" }
    if (-not $ticket) { throw "dmg Mac non notarisé : $Path. $hint" }
}

# Info.plist de l'app et de son extension : la version annoncée par version.json doit être celle de l'app.
function Assert-MacPlistVersion([string]$Root, [string]$Version) {
    foreach ($file in 'Info.plist', 'AutoFill-Info.plist') {
        $path = [IO.Path]::Combine($Root, 'macos', 'Resources', $file)
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "macos\Resources\$file est introuvable." }
        $text = [IO.File]::ReadAllText($path)
        foreach ($key in 'CFBundleShortVersionString', 'CFBundleVersion') {
            $found = [regex]::Match($text, "<key>$key</key>\s*<string>([^<]*)</string>").Groups[1].Value
            if ($found -cne $Version) {
                throw "macos\Resources\$file : $key vaut « $found », Directory.Build.props vaut $Version. Aligne-les avec macos/scripts/sync-version.sh puis reconstruis le dmg."
            }
        }
    }
}

# Le dmg de cette version seulement : -MacDmg, sinon macos\dist\asukey-<version>-mac.dmg. Rien d'autre n'est cherché.
function Find-MacDmg {
    param([string]$Preferred, [string]$Root, [string]$Version)
    $name = Get-MacDmgName $Version
    if ($Preferred) {
        if (-not (Test-Path -LiteralPath $Preferred -PathType Leaf)) { throw "dmg Mac introuvable : $Preferred" }
        $path = (Get-Item -LiteralPath $Preferred).FullName
        $given = [IO.Path]::GetFileName($path)
        if ($given -cne $name) { throw "Le dmg Mac doit s'appeler $name (reçu : $given). Un dmg d'une autre version ou d'essai ne peut pas être publié." }
    }
    else {
        $dist = [IO.Path]::Combine($Root, 'macos', 'dist')
        $path = [IO.Path]::Combine($dist, $name)
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            if (Test-Path -LiteralPath $dist) {
                Get-ChildItem -LiteralPath $dist -Filter '*.dmg' -File | ForEach-Object { Write-Warning "dmg ignoré : $($_.Name) (seul $name peut être publié)." }
            }
            return $null
        }
        $path = (Get-Item -LiteralPath $path).FullName
        if ([IO.Path]::GetFileName($path) -cne $name) { throw "Le dmg Mac doit s'appeler $name." }
    }
    Assert-MacPlistVersion $Root $Version
    Assert-MacDmgSigned $path $Version
    return $path
}

# version.json en ligne : le champ « mac » doit désigner le dmg de la version annoncée.
function Assert-MacManifest($Info, [string]$Repo) {
    $name = Get-MacDmgName $Info.version
    $listed = @($Info.sha256.PSObject.Properties | Where-Object { $_.Name -like '*.dmg' } | ForEach-Object { $_.Name })
    foreach ($l in $listed) { if ($l -cne $name) { throw "ALERTE : version.json annonce $l alors que la version est $($Info.version)." } }
    $mac = if ($Info.PSObject.Properties['mac']) { $Info.mac } else { $null }
    if (-not $mac) {
        if ($listed.Count) { throw "ALERTE : version.json a l'empreinte de $name sans l'annoncer dans « mac »." }
        return
    }
    $expected = "https://github.com/$Repo/releases/download/v$($Info.version)/$name"
    if ($mac -cne $expected) { throw "ALERTE : version.json annonce le dmg Mac $mac, attendu $expected." }
    if ($listed -cnotcontains $name) { throw "ALERTE : version.json n'a pas l'empreinte de $name." }
    if ([string]$Info.sha256.$name -notmatch '^[0-9a-fA-F]{64}$') { throw "ALERTE : l'empreinte de $name n'est pas un SHA-256." }
}

# Le site affiche le lien Mac depuis version.json (data-mac-link), ou porte un lien écrit en dur.
function Test-MacLink([string]$Html, [string]$Url) {
    return $Html.Contains($Url) -or ($Html -match '<template[^>]*\bdata-mac-ready\b' -and $Html -match '\bdata-mac-link\b')
}

# Page du site : les liens écrits en dur vers un dmg Mac passent à celui de cette version.
function Update-MacLinks([string]$Html, [string]$Repo, [string]$Version) {
    $name = Get-MacDmgName $Version
    $Html = [regex]::Replace($Html, "(github\.com/$([regex]::Escape($Repo))/releases/download/)v[0-9.]+/asukey-[0-9.]+-mac\.dmg", "`${1}v$Version/$name")
    return [regex]::Replace($Html, 'asukey-[0-9]+(?:\.[0-9]+)+-mac\.dmg', $name)
}

# ---------- Nouveautés ----------
# Lignes de la section « ## <version> » d'un journal.
function Get-ReleaseSection([string]$Path, [string]$Version) {
    $lines = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return , $lines.ToArray() }
    $in = $false
    foreach ($line in (Get-Content -LiteralPath $Path -Encoding UTF8)) {
        if ($line -match '^## ') {
            if ($in) { break }
            $in = $line -match "^## $([regex]::Escape($Version))(\s|$)"
            continue
        }
        if ($in) { $lines.Add($line) }
    }
    return , $lines.ToArray()
}

# Points de premier niveau, en texte brut : un lien Markdown devient « libellé (adresse) ».
function Get-ReleaseNotes([string[]]$Section) {
    $notes = New-Object System.Collections.Generic.List[string]
    foreach ($line in $Section) {
        if ($line -match '^- (.+)$') {
            $t = ($Matches[1] -replace '\*\*|`', '').Trim()
            if ($t) { $notes.Add([regex]::Replace($t, '\[([^\]]+)\]\((https://[^\s)]+)\)', '$1 ($2)')) }
        }
    }
    return , $notes.ToArray()
}
