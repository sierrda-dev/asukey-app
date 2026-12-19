# Enveloppe les fichiers d'installation dans un seul fichier .exe.
# L'EXE n'installe pas asukey tout seul : au double-clic, il extrait ces fichiers (dossiers conservés)
# puis lance « Installer asukey.cmd », qui approuve le certificat et installe le paquet MSIX signé.
# L'archive interne est collée à la fin de l'EXE (marque ASUKEYPL), pour que la mise à jour automatique
# puisse la lire sans lancer l'installateur. Cette archive n'est pas un téléchargement public.
# Signer l'EXE après cette étape.
#
#   powershell -ExecutionPolicy Bypass -File tools\setup\Make-SetupExe.ps1 `
#       -SourceDir release\asukey-0.4.2 -OutFile release\asukey-0.4.2-setup.exe -Version 0.4.2
#
# Le compilateur C# fourni avec Windows (.NET Framework) fabrique l'EXE. IExpress n'est pas utilisé :
# en ligne de commande il échoue souvent (code 1) hors session interactive.
# Signature facultative : -CertThumbprint (même certificat que le paquet MSIX).
# Aucun EXE n'est enregistré dans Git. release.ps1 joint ensuite seulement l'EXE.

param(
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true)][string]$OutFile,
    [string]$Version = '',
    [string]$CertThumbprint = ''
)

$ErrorActionPreference = 'Stop'

if ($env:OS -ne 'Windows_NT') { throw "L'installateur EXE se fabrique seulement sur Windows." }
if (-not (Test-Path -LiteralPath $SourceDir)) { throw "Dossier d'installation introuvable : $SourceDir" }

$source = (Resolve-Path -LiteralPath $SourceDir).Path
$launcher = Join-Path $source 'Installer asukey.cmd'
$msix = Get-ChildItem -LiteralPath (Join-Path $source 'fichiers') -Filter '*.msix' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not (Test-Path -LiteralPath $launcher)) { throw "Le dossier d'installation doit contenir « Installer asukey.cmd »." }
if (-not $msix) { throw "Le dossier d'installation doit contenir un paquet .msix dans fichiers\." }

$stub = Join-Path $PSScriptRoot 'SetupStub.cs'
if (-not (Test-Path -LiteralPath $stub)) { throw "SetupStub.cs est introuvable à côté de Make-SetupExe.ps1." }

$cscCandidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) { throw "csc.exe est introuvable : le compilateur C# de Windows (.NET Framework 4) est requis." }

$outFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
$outDir = Split-Path -Parent $outFull
if ($outDir -and -not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
if (Test-Path -LiteralPath $outFull) { Remove-Item -LiteralPath $outFull -Force }

$work = Join-Path $env:TEMP ("asukey-setup-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work | Out-Null
try {
    $zip = Join-Path $work 'payload.zip'
    Compress-Archive -Path (Join-Path $source '*') -DestinationPath $zip -Force

    $cscArgs = @(
        '/nologo', '/optimize+', '/target:exe',
        "/out:$outFull",
        '/reference:System.IO.Compression.dll',
        '/reference:System.IO.Compression.FileSystem.dll',
        $stub
    )
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $outFull)) {
        throw "La compilation de l'installateur EXE a échoué (code $LASTEXITCODE)."
    }

    # Archive après le programme. La signature, plus bas, doit venir après : elle se place en fin de fichier.
    $zipBytes = [IO.File]::ReadAllBytes($zip)
    $magic = [Text.Encoding]::ASCII.GetBytes('ASUKEYPL')
    $lenBytes = [BitConverter]::GetBytes([int64]$zipBytes.Length)
    $fs = [IO.File]::Open($outFull, [IO.FileMode]::Append, [IO.FileAccess]::Write)
    try {
        $fs.Write($zipBytes, 0, $zipBytes.Length)
        $fs.Write($magic, 0, $magic.Length)
        $fs.Write($lenBytes, 0, $lenBytes.Length)
    }
    finally { $fs.Dispose() }
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

if ($CertThumbprint) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw "signtool.exe est introuvable : impossible de signer l'installateur EXE." }
    & $signtool.FullName sign /fd SHA256 /sha1 $CertThumbprint /s My /tr http://timestamp.digicert.com /td SHA256 $outFull | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Horodatage indisponible : signature de l'EXE sans horodatage." -ForegroundColor Yellow
        & $signtool.FullName sign /fd SHA256 /sha1 $CertThumbprint /s My $outFull | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "La signature de $outFull a échoué." }
    }
}

$hash = (Get-FileHash -LiteralPath $outFull -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "Installateur EXE : $outFull"
if ($Version) { Write-Host "Version          : $Version" }
Write-Host "SHA-256          : $hash"
Write-Output $outFull
