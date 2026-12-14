# Met à jour la liste des suffixes publics (publicsuffix.org, MPL 2.0) dans asukey, sans Python (0.1.8).
# Même résultat que tools/psl/update.py ; tools\release.ps1 le lance avant chaque version.
#
#   powershell -ExecutionPolicy Bypass -File tools\psl\update.ps1             # télécharge la dernière liste
#   powershell -ExecutionPolicy Bypass -File tools\psl\update.ps1 liste.dat   # ou utilise un fichier déjà téléchargé
#
# Écrit src\Asukey.Core\Bridge\public_suffix_list.dat (application) et extension\psl.js (extension).
# Renvoie $true si la liste a changé.
param([string]$File)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$url = 'https://raw.githubusercontent.com/publicsuffix/list/main/public_suffix_list.dat'
if ($File) { $text = [IO.File]::ReadAllText($File, [Text.Encoding]::UTF8) }
else {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $text = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 60).Content
    if ($text -is [byte[]]) { $text = [Text.Encoding]::UTF8.GetString($text) }
}
if (-not $text.Contains('===BEGIN ICANN DOMAINS===') -or -not $text.Contains('===BEGIN PRIVATE DOMAINS===')) { throw "Ce fichier n'est pas la liste des suffixes publics." }

# Libellés non ASCII en punycode (« xn-- »), comme l'adresse vue par le navigateur (URL.hostname).
$idn = New-Object Globalization.IdnMapping
function ConvertTo-AsciiRule([string]$rule) {
    (($rule.ToLowerInvariant() -split '\.') | ForEach-Object {
        if ($_ -eq '*' -or $_ -cmatch '^[\x00-\x7F]*$') { $_ } else { $idn.GetAscii($_) }
    }) -join '.'
}
$exact = New-Object Collections.Generic.List[string]; $wild = New-Object Collections.Generic.List[string]; $exc = New-Object Collections.Generic.List[string]
foreach ($raw in $text -split "\r?\n") {
    $t = $raw.Trim(); if (-not $t) { continue }
    $line = ($t -split '\s+')[0]
    if ($line.StartsWith('//')) { continue }
    if ($line.StartsWith('!')) { $exc.Add((ConvertTo-AsciiRule $line.Substring(1))) }
    elseif ($line.StartsWith('*.')) { $wild.Add((ConvertTo-AsciiRule $line.Substring(2))) }
    else { $exact.Add((ConvertTo-AsciiRule $line)) }
}
if ($exact.Count -lt 5000) { throw "Liste trop courte ($($exact.Count) règles) : téléchargement incomplet ?" }

$utf8 = New-Object Text.UTF8Encoding $false
$dat = Join-Path $root 'src\Asukey.Core\Bridge\public_suffix_list.dat'
$js = Join-Path $root 'extension\psl.js'
$before = if (Test-Path $dat) { [IO.File]::ReadAllText($dat, $utf8) } else { '' }
[IO.File]::WriteAllText($dat, $text, $utf8)

$sb = New-Object Text.StringBuilder
foreach ($l in @(
    '// asukey — liste des suffixes publics (https://publicsuffix.org, MPL 2.0).',
    '// Généré par tools/psl/update.py : ne pas modifier à la main.',
    '// Même règle que l''application (PublicSuffixList.cs) : deux sites sont « le même » s''ils ont le même domaine',
    '// enregistrable (exemple.co.uk, boutique.myshopify.com) ; un suffixe public seul ne correspond qu''à lui-même.',
    '(function (g) {',
    '  ''use strict'';'
)) { [void]$sb.Append($l).Append("`n") }
[void]$sb.Append('  const EXACT = new Set("' + ($exact -join ',') + '".split(' + "','" + '));' + "`n")
[void]$sb.Append('  const WILD = new Set("' + ($wild -join ',') + '".split(' + "','" + '));' + "`n")
[void]$sb.Append('  const EXC = new Set("' + ($exc -join ',') + '".split(' + "','" + '));' + "`n")
[void]$sb.Append(@'
  const isIp = h => /^\d{1,3}(\.\d{1,3}){3}$/.test(h) || h.includes(':');
  function suffixLength(labels) {
    let best = 1;
    for (let n = 1; n <= labels.length; n++) {
      const c = labels.slice(-n).join('.');
      if (EXC.has(c)) return n - 1;
      if (EXACT.has(c)) best = Math.max(best, n);
      if (n < labels.length && WILD.has(c)) best = Math.max(best, n + 1);
    }
    return best;
  }
  // Domaine enregistrable, ou null (suffixe public seul, IP, nom sans point). Hôte attendu en ASCII (URL.hostname).
  function registrable(host) {
    const h = String(host || '').toLowerCase().replace(/\.$/, '');
    if (!h || !h.includes('.') || isIp(h)) return null;
    const labels = h.split('.');
    if (labels.some(l => !l)) return null;
    const s = suffixLength(labels);
    return s >= labels.length ? null : labels.slice(-(s + 1)).join('.');
  }
  const site = host => { const h = String(host || '').toLowerCase().replace(/\.$/, '').replace(/^www\./, ''); return registrable(h) || h; };
  const sameSite = (a, b) => !!a && !!b && site(a) === site(b);
  g.AsukeyPSL = Object.freeze({ registrable, site, sameSite, size: EXACT.size + WILD.size + EXC.size });
})(typeof globalThis !== 'undefined' ? globalThis : self);
'@.Replace("`r`n", "`n")).Append("`n")
[IO.File]::WriteAllText($js, $sb.ToString(), $utf8)

Write-Host "Liste des suffixes publics : $($exact.Count) règles, $($wild.Count) jokers, $($exc.Count) exceptions"
return ($before -ne $text)
