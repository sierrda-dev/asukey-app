# Clé de signature des versions d'asukey (0.1.5) : ECDSA P-256.
#
#   powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -New       crée la clé (une seule fois)
#   powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -Export    copie de secours (à ranger dans asukey)
#   powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -Import <fichier>   sur un nouveau PC
#   powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1            affiche l'état
#
# La clé privée reste sur ce PC, chiffrée par Windows pour ton compte (DPAPI) dans
# %APPDATA%\asukey-publication\signature.key. La clé publique est écrite dans le code des deux applications
# (src\Asukey.Core\Tools\ReleaseKey.cs et macos\Sources\CoffreKit\ReleaseKey.swift) : une fois une version publiée
# avec elle, asukey refusera toute mise à jour signée par une autre clé.
#
# IMPORTANT : fais une copie de secours (-Export) et range-la dans asukey (pièce jointe d'une note sécurisée).
# Sans cette clé, plus aucune mise à jour automatique ne pourra être publiée pour les versions déjà installées.
#
# Ce fichier sert aussi de bibliothèque à release.ps1 (chargé avec « . tools\signing-key.ps1 »).
param([switch]$New, [switch]$Export, [string]$Import)

$ErrorActionPreference = 'Stop'
$script:SigningRoot = Split-Path $PSScriptRoot -Parent
$script:SigningKeyPath = [IO.Path]::Combine($env:APPDATA, 'Coffre-publication', 'signature.key')

function New-CoffreEcdsa {
    return [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
}

function Get-CoffrePublicKey([System.Security.Cryptography.ECDsa]$ec) {
    $p = $ec.ExportParameters($false)
    return [Convert]::ToBase64String([byte[]](@(4) + $p.Q.X + $p.Q.Y))
}

function ConvertTo-CoffreKeyText([System.Security.Cryptography.ECDsa]$ec) {
    $p = $ec.ExportParameters($true)
    return (@{ curve = 'P-256'; d = [Convert]::ToBase64String($p.D); x = [Convert]::ToBase64String($p.Q.X); y = [Convert]::ToBase64String($p.Q.Y) } | ConvertTo-Json -Compress)
}

function ConvertFrom-CoffreKeyText([string]$text) {
    $o = $text | ConvertFrom-Json
    if ($o.curve -ne 'P-256') { throw "Fichier de clé inconnu." }
    $params = New-Object System.Security.Cryptography.ECParameters
    $params.Curve = [System.Security.Cryptography.ECCurve+NamedCurves]::nistP256
    $params.D = [Convert]::FromBase64String($o.d)
    $q = New-Object System.Security.Cryptography.ECPoint
    $q.X = [Convert]::FromBase64String($o.x); $q.Y = [Convert]::FromBase64String($o.y)
    $params.Q = $q
    $ec = New-CoffreEcdsa
    $ec.ImportParameters($params)
    return $ec
}

# Chiffrement par Windows pour le compte actuel (DPAPI), compatible Windows PowerShell 5.1 et PowerShell 7.
function Save-CoffreSigningKey([System.Security.Cryptography.ECDsa]$ec) {
    New-Item -ItemType Directory -Force (Split-Path $script:SigningKeyPath) | Out-Null
    $secure = ConvertTo-SecureString -String (ConvertTo-CoffreKeyText $ec) -AsPlainText -Force
    Set-Content -Path $script:SigningKeyPath -Value ($secure | ConvertFrom-SecureString) -Encoding ASCII
}

function Get-CoffreSigningKey {
    if (-not (Test-Path $script:SigningKeyPath)) { return $null }
    $secure = (Get-Content $script:SigningKeyPath -Raw).Trim() | ConvertTo-SecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $text = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    return ConvertFrom-CoffreKeyText $text
}

# Clé publique écrite dans le code des deux applications.
function Get-CoffreEmbeddedPublicKey {
    $cs = [IO.File]::ReadAllText(([IO.Path]::Combine($script:SigningRoot, 'src', 'Asukey.Core', 'Tools', 'ReleaseKey.cs')))
    if ($cs -match 'public const string PublicKey = "([^"]*)"') { return $Matches[1] }
    throw "ReleaseKey.cs : clé publique introuvable."
}

function Set-CoffreEmbeddedPublicKey([string]$publicKey) {
    $utf8 = New-Object System.Text.UTF8Encoding $true
    $cs = [IO.Path]::Combine($script:SigningRoot, 'src', 'Asukey.Core', 'Tools', 'ReleaseKey.cs')
    $t = [IO.File]::ReadAllText($cs)
    [IO.File]::WriteAllText($cs, [regex]::Replace($t, 'public const string PublicKey = "[^"]*"', "public const string PublicKey = `"$publicKey`""), $utf8)
    $swift = [IO.Path]::Combine($script:SigningRoot, 'macos', 'Sources', 'CoffreKit', 'ReleaseKey.swift')
    $t = [IO.File]::ReadAllText($swift)
    [IO.File]::WriteAllText($swift, [regex]::Replace($t, 'public static let publicKey = "[^"]*"', "public static let publicKey = `"$publicKey`""), (New-Object System.Text.UTF8Encoding $false))
}

# Signature (format r‖s de 64 octets, base64) des octets exacts d'un fichier.
function New-CoffreSignature([System.Security.Cryptography.ECDsa]$ec, [byte[]]$bytes) {
    return [Convert]::ToBase64String($ec.SignData($bytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256))
}

# Vérifie que la clé de ce PC correspond à celle intégrée aux applications ; renvoie la clé.
function Assert-CoffreSigningReady {
    $ec = Get-CoffreSigningKey
    if (-not $ec) { throw "Aucune clé de signature des versions sur ce PC. Crée-la une fois : powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -New (ou -Import <copie de secours> sur un nouveau PC)." }
    $embedded = Get-CoffreEmbeddedPublicKey
    $mine = Get-CoffrePublicKey $ec
    if ($embedded -ne $mine) { throw "La clé publique de ReleaseKey.cs ne correspond pas à la clé de signature de ce PC. Relance tools\signing-key.ps1 -New ou -Import, sans modifier ReleaseKey.cs à la main." }
    return $ec
}

# ---------- Utilisation directe ----------
if ($MyInvocation.InvocationName -eq '.') { return }

if ($New) {
    if (Test-Path $script:SigningKeyPath) { throw "Une clé existe déjà ($script:SigningKeyPath). Elle ne doit pas être remplacée : les versions installées n'accepteraient plus les mises à jour." }
    $embedded = Get-CoffreEmbeddedPublicKey
    if ($embedded) { throw "ReleaseKey.cs contient déjà une clé publique : importe la clé correspondante avec -Import <copie de secours>." }
    $ec = New-CoffreEcdsa
    Save-CoffreSigningKey $ec
    Set-CoffreEmbeddedPublicKey (Get-CoffrePublicKey $ec)
    Write-Host "Clé de signature créée : $script:SigningKeyPath" -ForegroundColor Green
    Write-Host "Clé publique écrite dans ReleaseKey.cs et ReleaseKey.swift : $(Get-CoffrePublicKey $ec)"
    Write-Host ""
    Write-Host "Maintenant, crée la copie de secours avec cette commande complète :" -ForegroundColor Yellow
    Write-Host "  powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -Export" -ForegroundColor Yellow
    Write-Host "puis range-la dans asukey." -ForegroundColor Yellow
    return
}

if ($Export) {
    $ec = Get-CoffreSigningKey
    if (-not $ec) { throw "Aucune clé sur ce PC." }
    $file = Join-Path ([Environment]::GetFolderPath('Desktop')) 'asukey - cle de signature des versions.json'
    [IO.File]::WriteAllText($file, (ConvertTo-CoffreKeyText $ec), (New-Object System.Text.UTF8Encoding $false))
    Write-Host "Copie de secours : $file" -ForegroundColor Green
    Write-Host "1. Dans asukey : nouvelle note sécurisée « Clé de signature des versions », ajoute ce fichier en pièce jointe."
    Write-Host "2. Supprime ensuite le fichier du Bureau (et de la Corbeille) : il n'est pas chiffré."
    return
}

if ($Import) {
    if (Test-Path $script:SigningKeyPath) { throw "Une clé existe déjà sur ce PC ($script:SigningKeyPath)." }
    $ec = ConvertFrom-CoffreKeyText ([IO.File]::ReadAllText((Resolve-Path $Import)))
    $embedded = Get-CoffreEmbeddedPublicKey
    $mine = Get-CoffrePublicKey $ec
    if ($embedded -and $embedded -ne $mine) { throw "Cette clé ne correspond pas à la clé publique de ReleaseKey.cs." }
    Save-CoffreSigningKey $ec
    if (-not $embedded) { Set-CoffreEmbeddedPublicKey $mine }
    Write-Host "Clé importée sur ce PC. Supprime le fichier de la copie de secours s'il traîne sur le disque." -ForegroundColor Green
    return
}

$ec = Get-CoffreSigningKey
$embedded = Get-CoffreEmbeddedPublicKey
if (-not $ec) { Write-Host "Aucune clé de signature sur ce PC. Crée-la avec -New (ou -Import <copie de secours>)." }
elseif ($embedded -eq (Get-CoffrePublicKey $ec)) { Write-Host "Clé de signature prête : $script:SigningKeyPath" -ForegroundColor Green }
else { Write-Host "La clé de ce PC ne correspond pas à ReleaseKey.cs." -ForegroundColor Red }
