# Génère src/Terminus/Resources/Strings.tsv (tabulations) à partir de tools/strings.pipe
$root = Split-Path -Parent $PSScriptRoot
$lines = Get-Content -Encoding UTF8 (Join-Path $root 'tools/strings.pipe')
$out = @("key`tfr`ten")
foreach ($l in $lines) {
  if ($l.Trim().Length -eq 0 -or $l.StartsWith('#')) { continue }
  $parts = $l.Split('|')
  if ($parts.Count -ne 3) { throw "Ligne invalide : $l" }
  $out += ($parts -join "`t")
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $root 'src/Terminus/Resources/Strings.tsv'), ($out -join "`n") + "`n", $utf8)
Write-Host "$($out.Count - 1) textes écrits"
