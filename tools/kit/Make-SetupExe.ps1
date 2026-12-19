# Enveloppe le kit d'installation dans un seul fichier .exe (IExpress, fourni avec Windows).
# L'EXE n'installe pas asukey tout seul : au double-clic, il extrait le kit puis lance
# « Installer asukey.cmd », qui approuve le certificat et installe le paquet MSIX signé.
#
#   powershell -ExecutionPolicy Bypass -File tools\kit\Make-SetupExe.ps1 `
#       -KitDir release\asukey-0.4.2 -OutFile release\asukey-0.4.2-setup.exe -Version 0.4.2
#
# Signature facultative : -CertThumbprint (même certificat que le paquet MSIX).
# Aucun EXE n'est enregistré dans Git. Les mises à jour automatiques continuent de télécharger le kit zip
# tant que version.json et le site n'annoncent pas un autre fichier.

param(
    [Parameter(Mandatory = $true)][string]$KitDir,
    [Parameter(Mandatory = $true)][string]$OutFile,
    [string]$Version = '',
    [string]$CertThumbprint = ''
)

$ErrorActionPreference = 'Stop'

if ($env:OS -ne 'Windows_NT') { throw "L'installateur EXE se fabrique seulement sur Windows (IExpress)." }
if (-not (Test-Path -LiteralPath $KitDir)) { throw "Dossier du kit introuvable : $KitDir" }

$kit = (Resolve-Path -LiteralPath $KitDir).Path
$launcher = Join-Path $kit 'Installer asukey.cmd'
$msix = Get-ChildItem -LiteralPath (Join-Path $kit 'fichiers') -Filter '*.msix' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not (Test-Path -LiteralPath $launcher)) { throw "Le kit doit contenir « Installer asukey.cmd »." }
if (-not $msix) { throw "Le kit doit contenir un paquet .msix dans fichiers\." }

$iexpress = Join-Path $env:SystemRoot 'System32\iexpress.exe'
if (-not (Test-Path -LiteralPath $iexpress)) { throw "IExpress est introuvable ($iexpress)." }

$outFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
$outDir = Split-Path -Parent $outFull
if ($outDir -and -not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
if (Test-Path -LiteralPath $outFull) { Remove-Item -LiteralPath $outFull -Force }

$work = Join-Path $env:TEMP ("asukey-setup-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work | Out-Null
try {
    $stage = Join-Path $work 'kit'
    Copy-Item -LiteralPath $kit -Destination $stage -Recurse -Force

    $files = @(Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName)
    if ($files.Count -eq 0) { throw "Le kit est vide." }

    $strings = New-Object System.Collections.Generic.List[string]
    $sourceLines = New-Object System.Collections.Generic.List[string]
    $i = 0
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($stage.Length).TrimStart('\')
        $strings.Add(('FILE{0}="{1}"' -f $i, $rel))
        $sourceLines.Add(('%FILE{0}%=' -f $i))
        $i++
    }

    $friendly = if ($Version) { "asukey $Version" } else { 'asukey' }
    $sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=1
HideExtractAnimation=0
UseLongFileName=1
InsideCompressed=1
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$outFull
FriendlyName=$friendly
AppLaunched=cmd /c "Installer asukey.cmd"
PostInstallCmd=<None>
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[Strings]
$($strings -join "`r`n")
[SourceFiles]
SourceFiles0=$stage\
[SourceFiles0]
$($sourceLines -join "`r`n")
"@
    $sedPath = Join-Path $work 'setup.sed'
    [IO.File]::WriteAllText($sedPath, $sed, [Text.Encoding]::Default)

    $p = Start-Process -FilePath $iexpress -ArgumentList @('/N', '/Q', $sedPath) -Wait -PassThru -NoNewWindow
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Test-Path -LiteralPath $outFull) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if ($p.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $outFull)) {
        throw "IExpress n'a pas produit l'installateur EXE (code $($p.ExitCode))."
    }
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
Write-Host "SHA-256          : $hash"
Write-Output $outFull
