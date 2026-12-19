# Vérifie que Make-SetupExe.ps1 produit un EXE à partir d'un dossier d'installation factice (CI Windows).
# N'installe rien, ne publie rien, n'écrit aucun binaire dans le dépôt.
# Le zip reste une charge utile interne : aucun fichier .zip ne doit être écrit à côté de l'EXE.
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP ("asukey-setup-selftest-" + [guid]::NewGuid().ToString('N'))
$kit = Join-Path $root 'kit'
$out = Join-Path $root 'asukey-selftest-setup.exe'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $kit 'fichiers') | Out-Null
    Set-Content -LiteralPath (Join-Path $kit 'Installer asukey.cmd') -Value "@echo off`r`necho essai" -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'LISEZ-MOI.txt') -Value "notice d'essai" -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'fichiers\Coffre_0.0.0_x64.msix') -Value 'msix-essai' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'fichiers\asukey.cer') -Value 'cer-essai' -Encoding ASCII

    & "$PSScriptRoot\Make-SetupExe.ps1" -KitDir $kit -OutFile $out -Version '0.0.0'
    if (-not (Test-Path -LiteralPath $out)) { throw "L'EXE d'essai n'a pas été créé." }
    if (Get-ChildItem -LiteralPath $root -Filter '*.zip' -File -ErrorAction SilentlyContinue) {
        throw "Un zip a été écrit à côté de l'EXE : le zip ne doit plus être un fichier distribué."
    }
    $len = (Get-Item -LiteralPath $out).Length
    if ($len -lt 1024) { throw "L'EXE d'essai est trop petit ($len octets)." }
    $bytes = [IO.File]::ReadAllBytes($out)
    if ($bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { throw "Le fichier produit n'est pas un EXE Windows." }
    $magic = [Text.Encoding]::ASCII.GetBytes('ASUKEYKT')
    $found = $false
    for ($i = $bytes.Length - 16; $i -ge [Math]::Max(0, $bytes.Length - 512KB); $i--) {
        $ok = $true
        for ($k = 0; $k -lt 8; $k++) { if ($bytes[$i + $k] -ne $magic[$k]) { $ok = $false; break } }
        if (-not $ok) { continue }
        $zipLen = [BitConverter]::ToInt64($bytes, $i + 8)
        $zipAt = $i - $zipLen
        if ($zipLen -ge 4 -and $zipAt -ge 0 -and $bytes[$zipAt] -eq 0x50 -and $bytes[$zipAt + 1] -eq 0x4B) { $found = $true; break }
    }
    if (-not $found) { throw "L'EXE d'essai ne contient pas les fichiers d'installation (marque ASUKEYKT)." }

    $release = Get-Content -LiteralPath (Join-Path $repo 'tools\release.ps1') -Raw -Encoding UTF8
    if ($release -match 'kit\.zip') { throw "tools\release.ps1 mentionne encore kit.zip." }
    if ($release -notmatch 'setup = "\$releaseUrl/asukey-\$version-setup\.exe"') { throw "version.json doit annoncer l'installateur EXE." }
    if ($release -match 'kit = "\$releaseUrl') { throw "version.json ne doit plus annoncer le kit zip." }
    if ($release -match 'Copy-Item "\$out\\asukey-\$version-kit\.zip"') { throw "Le kit zip ne doit plus être joint à la version GitHub." }

    Write-Host "OK : enveloppe EXE ($len octets), zip interne seulement."
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
