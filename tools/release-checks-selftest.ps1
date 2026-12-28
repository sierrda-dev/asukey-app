# Vérifie les contrôles de tools\release-checks.ps1 sur des fichiers factices (CI). Ne publie rien, ne signe rien.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\release-checks.ps1"

function Check([bool]$Ok, [string]$What) { if (-not $Ok) { throw "Échec : $What" }; Write-Host "  ok  $What" }
function Refused([scriptblock]$Action, [string]$What) {
    $failed = $false
    try { & $Action | Out-Null } catch { $failed = $true }
    Check $failed $What
}
function U32([long]$v) { return , [byte[]]@((($v -shr 24) -band 255), (($v -shr 16) -band 255), (($v -shr 8) -band 255), ($v -band 255)) }
function Join-Bytes([object[]]$Parts) {
    $ms = New-Object IO.MemoryStream
    foreach ($p in $Parts) { $b = [byte[]]$p; $ms.Write($b, 0, $b.Length) }
    return , $ms.ToArray()
}
function Blob([long]$Magic, [byte[]]$Body) { return , (Join-Bytes @((U32 $Magic), (U32 ($Body.Length + 8)), $Body)) }

# dmg factice : quelques octets, une signature au format de codesign, puis le pied « koly ».
function New-FakeDmg([string]$Path, [string]$Id, [switch]$Unsigned, [switch]$NoTicket, [switch]$Adhoc, [string]$Authority = 'Developer ID Application: Essai') {
    $ascii = [Text.Encoding]::ASCII
    $head = New-Object byte[] 1024
    $koly = New-Object byte[] 512
    [Array]::Copy($ascii.GetBytes('koly'), $koly, 4)
    if ($Unsigned) { [IO.File]::WriteAllBytes($Path, (Join-Bytes @($head, $koly))); return }
    $dir = New-Object byte[] 44
    [Array]::Copy((U32 0x20200), 0, $dir, 0, 4)
    if ($Adhoc) { [Array]::Copy((U32 2), 0, $dir, 4, 4) }
    [Array]::Copy((U32 52), 0, $dir, 12, 4)
    [Array]::Copy((U32 (53 + $Id.Length)), 0, $dir, 40, 4)
    $code = Blob 0xFADE0C02L (Join-Bytes @($dir, $ascii.GetBytes("$Id`0ABCDE12345`0")))
    $slots = @(, @(0, $code))
    $slots += , @(0x10000, (Blob 0xFADE0B01L $ascii.GetBytes($Authority)))
    if (-not $NoTicket) { $slots += , @(0x10002, (Blob 0xFADE0B01L $ascii.GetBytes('s8ch-essai'))) }
    $index = @(); $bodies = @(); $at = 12 + 8 * $slots.Count
    foreach ($s in $slots) { $index += , (U32 $s[0]); $index += , (U32 $at); $bodies += , $s[1]; $at += $s[1].Length }
    $sig = Join-Bytes (@((U32 0xFADE0CC0L), (U32 $at), (U32 $slots.Count)) + $index + $bodies)
    [Array]::Copy((U32 $head.Length), 0, $koly, 0x12C, 4)
    [Array]::Copy((U32 $sig.Length), 0, $koly, 0x134, 4)
    [IO.File]::WriteAllBytes($Path, (Join-Bytes @($head, $sig, $koly)))
}
function Set-Plist([string]$Root, [string]$File, [string]$Short, [string]$Build) {
    $dir = [IO.Path]::Combine($Root, 'macos', 'Resources')
    [void][IO.Directory]::CreateDirectory($dir)
    [IO.File]::WriteAllText([IO.Path]::Combine($dir, $File), "<dict><key>CFBundleShortVersionString</key><string>$Short</string>`n<key>CFBundleVersion</key><string>$Build</string></dict>")
}

$tmp = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'asukey-release-checks-' + [guid]::NewGuid().ToString('N'))
$savedAppData = $env:APPDATA
try {
    $root = [IO.Path]::Combine($tmp, 'depot')
    $dist = [IO.Path]::Combine($root, 'macos', 'dist')
    [void][IO.Directory]::CreateDirectory($dist)
    $env:APPDATA = [IO.Path]::Combine($tmp, 'appdata')
    $v = '9.8.7'
    $id = "asukey-$v-mac-publication"
    Set-Plist $root 'Info.plist' $v $v
    Set-Plist $root 'AutoFill-Info.plist' $v $v

    Write-Host "dmg Mac"
    Check ($null -eq (Find-MacDmg -Root $root -Version $v)) "aucun dmg : publication sans Mac"
    $old = [IO.Path]::Combine($dist, 'asukey-9.8.6-mac.dmg')
    New-FakeDmg $old 'asukey-9.8.6-mac-publication'
    $trial = [IO.Path]::Combine($dist, "asukey-$v-mac-essai.dmg")
    New-FakeDmg $trial '' -Unsigned
    Check ($null -eq (Find-MacDmg -Root $root -Version $v)) "autre version et essai ignorés dans macos\dist"
    Refused { Find-MacDmg -Preferred $old -Root $root -Version $v } "-MacDmg d'une autre version refusé"
    Refused { Find-MacDmg -Preferred $trial -Root $root -Version $v } "-MacDmg d'essai refusé"

    $dmg = [IO.Path]::Combine($dist, "asukey-$v-mac.dmg")
    New-FakeDmg $dmg '' -Unsigned
    Refused { Find-MacDmg -Root $root -Version $v } "dmg non signé refusé"
    New-FakeDmg $dmg $id -Adhoc
    Refused { Find-MacDmg -Root $root -Version $v } "signature ad hoc refusée"
    New-FakeDmg $dmg $id -Authority 'Apple Development: Essai'
    Refused { Find-MacDmg -Root $root -Version $v } "certificat de développement refusé"
    New-FakeDmg $dmg "asukey-$v-mac-essai"
    Refused { Find-MacDmg -Root $root -Version $v } "essai renommé refusé"
    New-FakeDmg $dmg 'asukey-9.8.6-mac-publication'
    Refused { Find-MacDmg -Root $root -Version $v } "ancienne version renommée refusée"
    New-FakeDmg $dmg $id -NoTicket
    Refused { Find-MacDmg -Root $root -Version $v } "dmg non notarisé refusé"
    New-FakeDmg $dmg $id
    Check ((Find-MacDmg -Root $root -Version $v) -eq (Get-Item -LiteralPath $dmg).FullName) "dmg de publication accepté"
    Check ((Find-MacDmg -Preferred $dmg -Root $root -Version $v) -eq (Get-Item -LiteralPath $dmg).FullName) "-MacDmg de publication accepté"
    Set-Plist $root 'Info.plist' '9.8.6' $v
    Refused { Find-MacDmg -Root $root -Version $v } "Info.plist désaligné refusé"
    Set-Plist $root 'Info.plist' $v $v
    Set-Plist $root 'AutoFill-Info.plist' $v '9.8.6'
    Refused { Find-MacDmg -Root $root -Version $v } "AutoFill-Info.plist désaligné refusé"

    Write-Host "version.json"
    $repo = 'exemple/asukey'
    $base = "https://github.com/$repo/releases/download/v$v"
    function Manifest([string]$Json) { return $Json | ConvertFrom-Json }
    Assert-MacManifest (Manifest "{`"version`":`"$v`",`"sha256`":{`"asukey-$v-setup.exe`":`"a`"}}") $repo
    Check $true "version sans Mac acceptée"
    Assert-MacManifest (Manifest "{`"version`":`"$v`",`"mac`":`"$base/asukey-$v-mac.dmg`",`"sha256`":{`"asukey-$v-mac.dmg`":`"$('a' * 64)`"}}") $repo
    Check $true "dmg de la bonne version accepté"
    Refused { Assert-MacManifest (Manifest "{`"version`":`"$v`",`"mac`":`"$base/asukey-$v-mac.dmg`",`"sha256`":{`"asukey-$v-mac.dmg`":`"a`"}}") $repo } "empreinte invalide signalée"
    Refused { Assert-MacManifest (Manifest "{`"version`":`"$v`",`"mac`":`"$base/asukey-9.8.6-mac.dmg`",`"sha256`":{`"asukey-9.8.6-mac.dmg`":`"a`"}}") $repo } "dmg d'une autre version signalé"
    Refused { Assert-MacManifest (Manifest "{`"version`":`"$v`",`"mac`":`"$base/asukey-$v-mac.dmg`",`"sha256`":{`"asukey-$v-setup.exe`":`"a`"}}") $repo } "empreinte du dmg absente signalée"

    Write-Host "Liens du site"
    $html = "<a href=`"https://github.com/$repo/releases/download/v9.8.6/asukey-9.8.6-mac.dmg`">Mac</a> asukey-9.8.6-mac.dmg asukey-9.8.6-setup.exe"
    $new = Update-MacLinks $html $repo $v
    Check ($new -ceq "<a href=`"$base/asukey-$v-mac.dmg`">Mac</a> asukey-$v-mac.dmg asukey-9.8.6-setup.exe") "liens Mac réécrits"
    $dynamic = '<template data-mac-ready><a class="btn" data-mac-link rel="noopener noreferrer">Télécharger pour Mac</a></template>'
    Check ((Update-MacLinks $dynamic $repo $v) -ceq $dynamic) "lien Mac lu depuis version.json laissé tel quel"
    Check (Test-MacLink $dynamic "$base/asukey-$v-mac.dmg") "lien Mac dynamique reconnu"
    Check (Test-MacLink $new "$base/asukey-$v-mac.dmg") "lien Mac écrit reconnu"
    Check (-not (Test-MacLink '<p>Mac</p>' "$base/asukey-$v-mac.dmg")) "page sans lien Mac signalée"

    Write-Host "Identité du Store"
    $out = [IO.Path]::Combine($root, 'release')
    [void][IO.Directory]::CreateDirectory([IO.Path]::Combine($out, 'site'))
    $legacy = [IO.Path]::Combine($out, 'store-identite.json')
    [IO.File]::WriteAllText($legacy, '{"IdentityName":"Essai"}')
    [IO.File]::WriteAllText([IO.Path]::Combine($out, 'ancien.exe'), 'x')
    $kept = Move-LegacyStoreIdentity $root
    Clear-ReleaseFolder $out
    Check ([IO.File]::ReadAllText($kept) -eq '{"IdentityName":"Essai"}') "identité reprise hors de release"
    Check (Test-Path -LiteralPath $legacy) "ancien fichier d'identité conservé"
    Check (@(Get-ChildItem -LiteralPath $out -Force).Count -eq 1) "le reste de release est vidé"
    [IO.File]::WriteAllText($kept, '{"IdentityName":"Nouvelle"}')
    [void](Move-LegacyStoreIdentity $root)
    Check ([IO.File]::ReadAllText($kept) -eq '{"IdentityName":"Nouvelle"}') "identité existante gardée"

    Write-Host "Nouveautés"
    $log = [IO.Path]::Combine($tmp, 'notes.md')
    [IO.File]::WriteAllText($log, "# Notes`n`n## 9.8.7.1`n`n- Correctif`n`n## $v — date`n`n- **Un** [lien](https://exemple.fr)`n  - sous-point`n`n## 9.8.6`n- Ancien`n")
    $notes = Get-ReleaseNotes (Get-ReleaseSection $log $v)
    Check ($notes.Count -eq 1 -and $notes[0] -eq 'Un lien (https://exemple.fr)') "section de la version lue"
    $json = [ordered]@{ macNotes = [string[]]$notes } | ConvertTo-Json -Depth 3
    Check ($json -match '"macNotes":\s*\[') "macNotes reste une liste"
    $none = Get-ReleaseNotes (Get-ReleaseSection $log '1.0.0')
    Check ($none.Count -eq 0) "section absente"
    $none = Get-ReleaseNotes (Get-ReleaseSection "$log.absent" $v)
    Check ($none.Count -eq 0) "journal absent"
}
finally {
    $env:APPDATA = $savedAppData
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host "Contrôles de publication : tout est bon." -ForegroundColor Green
