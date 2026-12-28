# Vérifie ce qui est réellement en ligne (0.2.0) : si quelqu'un prenait la main sur le compte GitHub, ce script le
# verrait. Il télécharge version.json et version.sig depuis le site, vérifie la signature avec la clé publique
# d'asukey (ReleaseKey.cs, la même que celle des applications installées), puis télécharge chaque fichier de la
# version GitHub et compare son empreinte SHA-256 à celle de version.json signé.
#
#   powershell -ExecutionPolicy Bypass -File tools\verifier-publication.ps1
#
# À lancer juste après release.ps1 -Publish, puis de temps en temps. Aucun compte ni clé privée nécessaires.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$site = 'https://sierrda-dev.github.io/asukey'
$cs = [IO.File]::ReadAllText((Join-Path $root 'src\Asukey.Core\Tools\ReleaseKey.cs'))
if ($cs -notmatch 'public const string PublicKey = "([^"]+)"') { throw "ReleaseKey.cs : clé publique introuvable." }
$raw = [Convert]::FromBase64String($Matches[1])
$ec = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECParameters]@{
    Curve = [System.Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256')
    Q = [System.Security.Cryptography.ECPoint]@{ X = $raw[1..32]; Y = $raw[33..64] } })

Add-Type -AssemblyName System.Net.Http   # Windows PowerShell 5.1
$http = New-Object System.Net.Http.HttpClient
$manifest = $http.GetByteArrayAsync("$site/version.json?t=$([DateTime]::UtcNow.Ticks)").GetAwaiter().GetResult()
$sig = [Convert]::FromBase64String($http.GetStringAsync("$site/version.sig?t=$([DateTime]::UtcNow.Ticks)").GetAwaiter().GetResult().Trim())
if (-not $ec.VerifyData($manifest, $sig, [System.Security.Cryptography.HashAlgorithmName]::SHA256)) {
    throw "ALERTE : version.json n'est pas signé par ta clé. Le site a peut-être été modifié par quelqu'un d'autre. Vérifie ton compte GitHub."
}
$info = [Text.Encoding]::UTF8.GetString($manifest) | ConvertFrom-Json
Write-Host "version.json : signature valide (asukey $($info.version), $($info.date))" -ForegroundColor Green
if (-not $info.setup) { throw "ALERTE : version.json n'annonce pas l'installateur EXE (setup)." }
if ($info.kit) { throw "ALERTE : version.json annonce encore l'ancien fichier zip. Ce fichier ne doit plus être public." }
$setupName = [IO.Path]::GetFileName(([Uri]$info.setup).AbsolutePath)
$setupHash = $info.sha256.PSObject.Properties | Where-Object { $_.Name -eq $setupName } | Select-Object -First 1
if (-not $setupHash) { throw "ALERTE : version.json n'a pas l'empreinte de $setupName." }

. "$PSScriptRoot\release-checks.ps1"
Assert-MacManifest $info 'sierrda-dev/asukey'

$base = "https://github.com/sierrda-dev/asukey/releases/download/v$($info.version)"
$problems = 0
foreach ($p in $info.sha256.PSObject.Properties) {
    try {
        $bytes = $http.GetByteArrayAsync("$base/$($p.Name)").GetAwaiter().GetResult()
        $sha = [System.Security.Cryptography.SHA256]::Create()
        $hash = ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLower()
        if ($hash -eq $p.Value) { Write-Host "  ok      $($p.Name)" }
        else { Write-Host "  MODIFIÉ $($p.Name)" -ForegroundColor Red; $problems++ }
    } catch { Write-Host "  ABSENT  $($p.Name) ($($_.Exception.Message))" -ForegroundColor Yellow; $problems++ }
}
if ($problems) { throw "ALERTE : $problems fichier(s) de la version GitHub ne correspondent pas à version.json signé. Vérifie ton compte GitHub." }
Write-Host "Tout correspond : la publication en ligne est bien celle que tu as signée." -ForegroundColor Green
