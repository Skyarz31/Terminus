# Génère src/Terminus/Resources/Strings.tsv (tabulations).
# Sources : tools/strings.pipe (clé|français|anglais) et tools/lang/<code>.pipe (clé|texte) pour chaque autre langue.
$root = Split-Path -Parent $PSScriptRoot
$langs = @('es','pt-BR','de','it','ru','pl','tr','ko','zh-Hans','zh-Hant')
$base = [ordered]@{}
foreach ($l in (Get-Content -Encoding UTF8 (Join-Path $root 'tools/strings.pipe'))) {
  if ($l.Trim().Length -eq 0 -or $l.StartsWith('#')) { continue }
  $parts = $l.Split('|')
  if ($parts.Count -ne 3) { throw "Ligne invalide : $l" }
  $base[$parts[0]] = @($parts[1], $parts[2])
}
$tr = @{}
foreach ($code in $langs) {
  $tr[$code] = @{}
  $file = Join-Path $root "tools/lang/$code.pipe"
  if (-not (Test-Path $file)) { continue }
  foreach ($l in (Get-Content -Encoding UTF8 $file)) {
    if ($l.Trim().Length -eq 0 -or $l.StartsWith('#')) { continue }
    $i = $l.IndexOf('|')
    if ($i -lt 1) { throw "Ligne invalide ($code) : $l" }
    $key = $l.Substring(0, $i)
    if (-not $base.Contains($key)) { throw "Clé inconnue ($code) : $key" }
    $tr[$code][$key] = $l.Substring($i + 1)
  }
}
$out = @("key`tfr`ten`t" + ($langs -join "`t"))
foreach ($key in $base.Keys) {
  $row = @($key, $base[$key][0], $base[$key][1])
  foreach ($code in $langs) { $row += $(if ($tr[$code].ContainsKey($key)) { $tr[$code][$key] } else { '' }) }
  $out += ($row -join "`t")
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $root 'src/Terminus/Resources/Strings.tsv'), ($out -join "`n") + "`n", $utf8)
Write-Host "$($out.Count - 1) textes écrits"
foreach ($code in $langs) { Write-Host ("  {0,-8} {1}/{2}" -f $code, $tr[$code].Count, $base.Count) }
