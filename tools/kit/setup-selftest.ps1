# Vérifie que Make-SetupExe.ps1 produit un EXE à partir d'un kit factice (CI Windows).
# N'installe rien, ne publie rien, n'écrit aucun binaire dans le dépôt.
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP ("asukey-setup-selftest-" + [guid]::NewGuid().ToString('N'))
$kit = Join-Path $root 'kit'
$out = Join-Path $root 'asukey-selftest-setup.exe'
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $kit 'fichiers') | Out-Null
    Set-Content -LiteralPath (Join-Path $kit 'Installer asukey.cmd') -Value "@echo off`r`necho essai" -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'LISEZ-MOI.txt') -Value "kit d'essai" -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'fichiers\Coffre_0.0.0_x64.msix') -Value 'msix-essai' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $kit 'fichiers\asukey.cer') -Value 'cer-essai' -Encoding ASCII

    & "$PSScriptRoot\Make-SetupExe.ps1" -KitDir $kit -OutFile $out -Version '0.0.0'
    if (-not (Test-Path -LiteralPath $out)) { throw "L'EXE d'essai n'a pas été créé." }
    $len = (Get-Item -LiteralPath $out).Length
    if ($len -lt 1024) { throw "L'EXE d'essai est trop petit ($len octets)." }
    $mz = [IO.File]::ReadAllBytes($out)[0..1]
    if ($mz[0] -ne 0x4D -or $mz[1] -ne 0x5A) { throw "Le fichier produit n'est pas un EXE Windows." }
    Write-Host "OK : enveloppe EXE ($len octets)."
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
