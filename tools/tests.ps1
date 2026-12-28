# Lance tous les tests automatiques d'asukey sur ce PC (0.1.6.1).
#   powershell -ExecutionPolicy Bypass -File tools\tests.ps1          # tests du cœur, JavaScript et traductions
#   powershell -ExecutionPolicy Bypass -File tools\tests.ps1 -E2E     # + tests de bout en bout dans Chrome
# La CI GitHub (.github/workflows/ci.yml) lance les mêmes, plus les tests du cœur Mac (swift test).
param([switch]$E2E)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$failed = @()
function Run($name, [scriptblock]$block) {
    Write-Host ""; Write-Host "== $name" -ForegroundColor Cyan
    & $block
    if ($LASTEXITCODE -ne 0) { $script:failed += $name; Write-Host "ÉCHEC : $name" -ForegroundColor Red }
}
Push-Location $root
try {
    Run "Cœur (.NET)" { dotnet run --project tests/Asukey.Tests -c Release }
    Run "Contrôles de publication" { & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\release-checks-selftest.ps1" }
    Run "Liste des suffixes publics (extension)" { node extension/psl.test.js }
    Run "Syntaxe de l'extension" { node --check extension/background.js; node --check extension/autofill.js; node --check extension/content.js }
    if ($E2E) {
        Run "Hôte de test (pour les tests de bout en bout)" { dotnet build tests/Asukey.TestHost }
        if (-not $env:CHROME) {
            $env:CHROME = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe", "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
        }
        if (-not $env:CHROME) { throw "Google Chrome est introuvable : installe-le, ou indique son chemin dans la variable CHROME." }
        Push-Location tests/e2e
        try {
            Run "Installation de playwright-core" { npm install --no-save playwright-core@1 }
            Run "Bout en bout : remplissage, enregistrement, passkeys" { node autofill.e2e.js }
            Run "Bout en bout : cartes, identités, deux pages" { node forms.e2e.js }
            Run "Bout en bout : cadres intégrés, étapes, code 2FA" { node frames.e2e.js }
        } finally { Pop-Location }
    }
} finally { Pop-Location }
Write-Host ""
if ($failed.Count -gt 0) { Write-Host "Échecs : $($failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host "Tous les tests sont passés." -ForegroundColor Green
