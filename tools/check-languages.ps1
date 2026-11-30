# Compares the UI texts in the code (every L.T("...")) with each language pack in languages\.
# Lists texts a pack does not translate yet and entries no longer used by the code.
# Usage (Windows PowerShell 5.1 or PowerShell 7): powershell -ExecutionPolicy Bypass -File tools\check-languages.ps1 [-Strict]
# With -Strict the script exits with code 1 when a pack is missing texts.
param([switch]$Strict)

$root = Split-Path -Parent $PSScriptRoot
$rx = [regex]'L\.T\("((?:[^"\\]|\\.)*)"\)'

function Convert-FromCSharp([string]$s) {
  $sb = New-Object System.Text.StringBuilder
  for ($i = 0; $i -lt $s.Length; $i++) {
    $c = $s[$i]
    if ($c -eq '\' -and $i + 1 -lt $s.Length) {
      $i++; $n = $s[$i]
      switch ($n) { 'n' { [void]$sb.Append("`n") } 'r' { [void]$sb.Append("`r") } 't' { [void]$sb.Append("`t") } default { [void]$sb.Append($n) } }
    } else { [void]$sb.Append($c) }
  }
  $sb.ToString()
}

function Convert-FromPack([string]$s) {
  $sb = New-Object System.Text.StringBuilder
  for ($i = 0; $i -lt $s.Length; $i++) {
    $c = $s[$i]
    if ($c -eq '\' -and $i + 1 -lt $s.Length) {
      $i++; $n = $s[$i]
      switch ($n) { 'n' { [void]$sb.Append("`n") } 'r' { [void]$sb.Append("`r") } 't' { [void]$sb.Append("`t") } 's' { [void]$sb.Append(' ') } default { [void]$sb.Append($n) } }
    } else { [void]$sb.Append($c) }
  }
  $sb.ToString()
}

function Format-ForPack([string]$s) {
  $t = $s.Replace('\', '\\').Replace("`n", '\n').Replace("`r", '\r').Replace("`t", '\t')
  $lead = $t.Length - $t.TrimStart(' ').Length
  $trail = $t.Length - $t.TrimEnd(' ').Length
  ('\s' * $lead) + $t.Trim(' ') + ('\s' * $trail)
}

$keys = New-Object 'System.Collections.Generic.HashSet[string]'
Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object {
  $code = [IO.File]::ReadAllText($_.FullName)
  foreach ($m in $rx.Matches($code)) { [void]$keys.Add((Convert-FromCSharp $m.Groups[1].Value)) }
}
"UI texts in the code: $($keys.Count)"

$failed = $false
Get-ChildItem (Join-Path $root 'languages') -Filter *.lang | ForEach-Object {
  $pack = @{}
  foreach ($line in [IO.File]::ReadAllLines($_.FullName, [Text.Encoding]::UTF8)) {
    if ($line.Length -eq 0 -or $line[0] -eq '#' -or $line[0] -eq '@') { continue }
    $i = $line.IndexOf(' = ')
    if ($i -le 0) { continue }
    $pack[(Convert-FromPack $line.Substring(0, $i))] = $true
  }
  $missing = @($keys | Where-Object { -not $pack.ContainsKey($_) } | Sort-Object)
  $unused = @($pack.Keys | Where-Object { -not $keys.Contains($_) } | Sort-Object)
  ""
  "$($_.Name): $($pack.Count) entries, $($missing.Count) missing, $($unused.Count) unused"
  foreach ($k in $missing) { "  missing: " + (Format-ForPack $k) + " = " }
  foreach ($k in $unused) { "  unused:  " + (Format-ForPack $k) }
  if ($missing.Count -gt 0) { $failed = $true }
}
if ($Strict -and $failed) { exit 1 }
