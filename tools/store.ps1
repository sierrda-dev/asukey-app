# Paquet pour le Microsoft Store (0.1.5, simplifié en 0.1.7).
#
# La première fois, avec les trois valeurs de l'Espace partenaires (ton application › Gestion des produits ›
# Identité du produit) :
#   powershell -ExecutionPolicy Bypass -File tools\store.ps1 `
#       -IdentityName "12345sierrda-dev.asukey" -Publisher "CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX" -PublisherDisplayName "sierrda-dev"
# Elles sont alors retenues dans %APPDATA%\Coffre-publication\store-identite.json (jamais envoyé sur GitHub). Les fois suivantes :
#   powershell -ExecutionPolicy Bypass -File tools\store.ps1
# Le script produit release\store\asukey_<version>_x64.msixupload et _arm64.msixupload, à déposer ensemble dans « Packages » de la soumission.
# Différences avec la version distribuée par GitHub :
#   - identité et éditeur fournis par le Store (le Store signe lui-même : pas de certificat) ;
#   - pas d'autorisation « packageManagement » : les mises à jour passent par le Store, et asukey ne vérifie plus
#     rien lui-même quand il vient du Store (détection automatique au lancement).
param(
    [string]$IdentityName,
    [string]$Publisher,
    [string]$PublisherDisplayName,
    [switch]$NoArm64,
    [switch]$NoReadyToRun,
    [switch]$KeepBuild,  # garde release\_store_build (pour le Kit de certification des applications Windows)
    [switch]$SansCloud
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
# Identifiants des services cloud (0.2.0) : sans CloudApps.Local.cs, la version publiée n'aurait ni OneDrive ni
# Google Drive. Fichier local de l'éditeur, jamais sur GitHub ni dans les archives.
if (-not $SansCloud -and -not (Test-Path (Join-Path $root 'src\Asukey.Core\Sync\CloudApps.Local.cs'))) {
    throw "src\Asukey.Core\Sync\CloudApps.Local.cs est absent : la synchro OneDrive et Google Drive serait désactivée. Remets ta copie de ce fichier (ou ajoute -SansCloud pour publier sans)."
}

# Identité du Store : donnée ici, ou retenue depuis la dernière fois (0.1.7).
. "$PSScriptRoot\release-checks.ps1"
$identityFile = Move-LegacyStoreIdentity $root
$where = "Espace partenaires › ton application › Gestion des produits › Identité du produit"
function Test-StoreIdentity($name, $publisher, $display) {
    # Valeurs réelles attendues, pas les exemples de la documentation (« … », « XXXX », « <…> »).
    if ($name -notmatch '^[A-Za-z0-9][A-Za-z0-9.\-]{2,49}$') { throw "IdentityName « $name » n'est pas valable : copie « Package/Identity/Name » ($where), par exemple 12345sierrda-dev.asukey." }
    if ($publisher -notmatch '^CN=[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$') { throw "Publisher « $publisher » n'est pas valable : copie « Package/Identity/Publisher » ($where), de la forme CN=1A2B3C4D-…, sans le raccourcir." }
    if ($display.Length -lt 1 -or $display -match '…|<|>|XXXX') { throw "PublisherDisplayName « $display » n'est pas valable : copie « Package/Properties/PublisherDisplayName » ($where)." }
}
if ($IdentityName -or $Publisher -or $PublisherDisplayName) {
    if (-not ($IdentityName -and $Publisher -and $PublisherDisplayName)) { throw "Donne les trois valeurs ensemble : -IdentityName, -Publisher et -PublisherDisplayName ($where)." }
    Test-StoreIdentity $IdentityName $Publisher $PublisherDisplayName
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($identityFile))
    @{ IdentityName = $IdentityName; Publisher = $Publisher; PublisherDisplayName = $PublisherDisplayName } | ConvertTo-Json | Set-Content -LiteralPath $identityFile -Encoding UTF8
}
elseif (Test-Path -LiteralPath $identityFile) {
    $saved = Get-Content -LiteralPath $identityFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $IdentityName) { $IdentityName = $saved.IdentityName }
    if (-not $Publisher) { $Publisher = $saved.Publisher }
    if (-not $PublisherDisplayName) { $PublisherDisplayName = $saved.PublisherDisplayName }
}
if (-not ($IdentityName -and $Publisher -and $PublisherDisplayName)) {
    throw "Identité du Store inconnue. Donne-la une fois : -IdentityName … -Publisher … -PublisherDisplayName … (Espace partenaires › ton application › Gestion des produits › Identité du produit)."
}
Test-StoreIdentity $IdentityName $Publisher $PublisherDisplayName
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
# Le Microsoft Store exige un dernier chiffre à 0 : un correctif « 0.1.5.1 » (publié sur GitHub) n'y va pas.
if (($version -split '\.').Count -ge 4) { throw "Version $version : le Microsoft Store exige un quatrième chiffre à 0. Les correctifs 0.x.y.z se publient sur GitHub ; pour le Store, publie la prochaine version (ex. 0.1.6)." }
$out = Join-Path $root 'release\store'
$work = Join-Path $root 'release\_store_build'
function Step($t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -prerelease -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw "MSBuild est introuvable : installe la charge de travail « Développement d'applications WinUI » dans Visual Studio." }

# Manifeste du Store : copie modifiée, l'original est remis en place à la fin quoi qu'il arrive.
$manifestPath = "$root\src\Asukey.App\Package.appxmanifest"
$originalBytes = [IO.File]::ReadAllBytes($manifestPath)
$original = [IO.File]::ReadAllText($manifestPath)
try {
    Step "Manifeste du Store ($IdentityName, version $version.0)"
    $xml = [xml]$original
    $ns = New-Object Xml.XmlNamespaceManager $xml.NameTable
    $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $ns.AddNamespace('rescap', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities')
    $id = $xml.SelectSingleNode('/m:Package/m:Identity', $ns)
    $id.SetAttribute('Name', $IdentityName); $id.SetAttribute('Publisher', $Publisher); $id.SetAttribute('Version', "$version.0")
    $xml.SelectSingleNode('/m:Package/m:Properties/m:PublisherDisplayName', $ns).InnerText = $PublisherDisplayName
    $pm = $xml.SelectSingleNode("//rescap:Capability[@Name='packageManagement']", $ns)
    if ($pm) { [void]$pm.ParentNode.RemoveChild($pm) }
    $settings = New-Object Xml.XmlWriterSettings; $settings.Indent = $true; $settings.Encoding = New-Object Text.UTF8Encoding $true
    $w = [Xml.XmlWriter]::Create($manifestPath, $settings); $xml.Save($w); $w.Dispose()

    Step "Paquet .msixupload"
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    # Compilation propre : un manifeste déjà généré lors d'un essai précédent (autre identité, dossier Upload) ne doit
    # pas être réutilisé. Seuls les dossiers Release sont vidés : la version Debug lancée depuis Visual Studio reste.
    foreach ($kind in 'obj', 'bin') {
        Get-ChildItem "$root\src\Asukey.App\$kind" -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $release = Join-Path $_.FullName 'Release'
            if (Test-Path $release) {
                Remove-Item $release -Recurse -Force -ErrorAction SilentlyContinue
                if (Test-Path $release) { throw "Impossible de vider $release : ferme asukey (version Release) et réessaie." }
            }
        }
    }
    # Un paquet par processeur (0.1.7) : construire x64 et ARM64 d'un seul coup (bundle) mélange les identifiants
    # d'exécution (erreur NETSDK1032). L'Espace partenaires accepte plusieurs paquets dans une même soumission.
    $platforms = if ($NoArm64) { @('x64') } else { @('x64', 'ARM64') }
    New-Item -ItemType Directory -Force $out | Out-Null
    Get-ChildItem $out -Filter "asukey_$version*.msixupload" -ErrorAction SilentlyContinue | Remove-Item -Force
    $ready = @()
    foreach ($p in $platforms) {
        $rid = "win-$($p.ToLowerInvariant())"
        Step "Paquet $p ($rid)"
        & $msbuild "$root\src\Asukey.App\Asukey.App.csproj" /restore /m /v:minimal /nologo `
            /p:Configuration=Release "/p:Platform=$p" "/p:RuntimeIdentifier=$rid" `
            /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=StoreUpload /p:AppxBundle=Never `
            /p:AppxPackageSigningEnabled=false "/p:AppxPackageDir=$work\$p\\" "/p:PublishReadyToRun=$(if ($NoReadyToRun) { 'false' } else { 'true' })"
        if ($LASTEXITCODE -ne 0) { throw "La compilation pour le Store ($p) a échoué (voir les erreurs ci-dessus)." }
        $upload = Get-ChildItem "$work\$p" -Recurse -Include *.msixupload, *.appxupload | Select-Object -First 1
        if (-not $upload) { throw "Aucun fichier .msixupload produit pour $p." }
        $dest = Join-Path $out "asukey_${version}_$($p.ToLowerInvariant()).msixupload"
        Copy-Item $upload.FullName $dest -Force
        $ready += $dest
    }
    Write-Host ""
    Write-Host "Prêt :" -ForegroundColor Green
    $ready | ForEach-Object { Write-Host "  $_" -ForegroundColor Green }
    Write-Host "Dépose ces fichiers ensemble dans l'Espace partenaires › ta soumission › Packages. Fiche du Store : docs\STORE.md."
    Write-Host "Conseil : lance d'abord le Kit de certification des applications Windows (appcert.exe) sur ce paquet."
}
finally {
    [IO.File]::WriteAllBytes($manifestPath, $originalBytes)
    if (-not $KeepBuild) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}
