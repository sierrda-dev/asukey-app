# Installe ou met à jour asukey depuis les fichiers extraits par l'installateur. Lancé par « Installer asukey.cmd ».
# 1. Le certificat de l'éditeur (asukey.cer) est ajouté aux « Personnes autorisées » de l'ordinateur :
#    Windows demande une autorisation d'administrateur, une seule fois.
# 2. Le paquet MSIX est installé pour l'utilisateur courant (une mise à jour conserve le coffre et les réglages).
# 3. (0.1.6.1) L'éditeur est devenu « sierrda-dev » : un asukey installé avec l'ancien éditeur (Erc.Coffre) est une
#    autre application pour Windows. Au premier lancement, la nouvelle reprend ses réglages ; ce script retire
#    ensuite l'ancienne, une fois la reprise confirmée. Le coffre (dans Documents) n'est jamais touché.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$PackageName = 'sierrda-dev.asukey'
$OldPackageNames = @('Erc.Coffre')
try {
    Get-ChildItem (Split-Path $here -Parent) -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

    Write-Host ""
    Write-Host "  Installation d'asukey" -ForegroundColor Cyan
    Write-Host "  ----------------------"

    $cer = Join-Path $here 'asukey.cer'
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer)
    $trusted = Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
    if (-not $trusted) {
        Write-Host "  1/2  Windows va demander l'autorisation d'approuver l'éditeur d'asukey ($($cert.Subject))."
        Write-Host "       Réponds « Oui » : c'est nécessaire une seule fois."
        $cmd = "`$ErrorActionPreference = 'Stop'; Import-Certificate -FilePath '$($cer.Replace("'", "''"))' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
        $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cmd))
        $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $enc"
        $ok = Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
        if ($p.ExitCode -ne 0 -or -not $ok) { throw "Le certificat n'a pas pu être approuvé (autorisation refusée ?)." }
    } else {
        Write-Host "  1/2  Éditeur déjà approuvé."
    }

    $arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x64' }
    $msix = Get-ChildItem $here -Filter "*_$arch.msix" | Select-Object -First 1
    if (-not $msix) { $msix = Get-ChildItem $here -Filter '*.msix' | Select-Object -First 1 }
    if (-not $msix) { throw "Aucun paquet .msix dans le dossier « fichiers »." }

    $old = @($OldPackageNames | ForEach-Object { Get-AppxPackage -Name $_ -ErrorAction SilentlyContinue } | Where-Object { $_ -and -not $_.IsDevelopmentMode })
    if ($old.Count -gt 0) {
        # L'ancienne version doit être fermée : la nouvelle utilise le même port pour l'extension du navigateur.
        Get-Process -Name Coffre, asukey -ErrorAction SilentlyContinue | Where-Object { $p = $_.Path; $old | Where-Object { $p -and $p.StartsWith($_.InstallLocation, [StringComparison]::OrdinalIgnoreCase) } } | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    $before = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
    if ($before -and $before.IsDevelopmentMode) {
        # Version lancée depuis Visual Studio (F5) : Windows refuse de la remplacer par un paquet installé.
        Write-Host ""
        Write-Host "  Une version de développement d'asukey (lancée depuis Visual Studio) est installée." -ForegroundColor Yellow
        Write-Host "  Elle doit être retirée avant d'installer le paquet. Ton coffre (dans Documents) n'est pas touché,"
        Write-Host "  mais les réglages de cette version (Windows Hello, navigateurs associés…) seront à refaire."
        $answer = Read-Host "  La retirer maintenant ? (O/N)"
        if ($answer -notmatch '^[oOyY]') { throw "Installation annulée : version de développement conservée." }
        Remove-AppxPackage -Package $before.PackageFullName
        $before = $null
    }
    Write-Host ("  2/2  " + $(if ($before) { "Mise à jour d'asukey $($before.Version)…" } else { "Installation d'asukey…" }))
    $deps = @(Get-ChildItem (Join-Path $here "dependances\$arch") -Include *.appx, *.msix -Recurse -ErrorAction SilentlyContinue | ForEach-Object FullName)
    if ($deps.Count -gt 0) { Add-AppxPackage -Path $msix.FullName -DependencyPath $deps -ForceApplicationShutdown }
    else { Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown }
    $pkg = Get-AppxPackage -Name $PackageName
    if (-not $pkg) { throw "asukey n'apparaît pas dans les applications installées après l'installation." }
    Write-Host ""
    Write-Host "  asukey $($pkg.Version) est installé. Il est dans le menu Démarrer." -ForegroundColor Green
    Write-Host "  Ton coffre (dans Documents) n'est jamais effacé par une installation ou une mise à jour."
    Start-Process explorer.exe -ArgumentList "shell:AppsFolder\$($pkg.PackageFamilyName)!App"

    if ($old.Count -gt 0) {
        # Ancienne installation (éditeur « Erc ») : attendre que la nouvelle ait repris les réglages, puis la retirer.
        Write-Host ""
        Write-Host "  Reprise des réglages de l'ancienne installation d'asukey…"
        # Dossier des données : « asukey » depuis la 0.2.1, « Coffre » avant.
        $markers = @('asukey', 'Coffre') | ForEach-Object { Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalCache\Local\$_\reprise-installation.json" }
        for ($i = 0; $i -lt 60 -and -not ($markers | Where-Object { Test-Path $_ }); $i++) { Start-Sleep -Seconds 1 }
        if ($markers | Where-Object { Test-Path $_ }) {
            foreach ($o in $old) { Remove-AppxPackage -Package $o.PackageFullName -ErrorAction SilentlyContinue }
            Write-Host "  Réglages repris ; l'ancienne installation a été retirée." -ForegroundColor Green
            Write-Host "  Si tu utilisais Windows Hello, réactive-le : Réglages › Sécurité › Windows Hello."
        } else {
            Write-Host "  asukey n'a pas encore repris les réglages : l'ancienne installation est conservée." -ForegroundColor Yellow
            Write-Host "  Ouvre asukey depuis le menu Démarrer, puis relance « Installer asukey » pour la retirer."
        }
    }
    exit 0
}
catch {
    Write-Host ""
    Write-Host "  L'installation a échoué : $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "  Voir « SI L'INSTALLATION NE FONCTIONNE PAS » dans LISEZ-MOI.txt."
    exit 1
}
