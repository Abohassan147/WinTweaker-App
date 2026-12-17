# Generates WinTweaker\Resources\Ui.resx (English) and Ui.ar.resx (Arabic) from tools\ui-strings.txt.
# File format: a line "#Key", then the English text, then the Arabic text. "\n" inside a text means a line break.
# Run:  powershell -ExecutionPolicy Bypass -File tools\gen-ui-resx.ps1
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $PSScriptRoot 'ui-strings.txt'
$lines = [System.IO.File]::ReadAllLines($src, [System.Text.Encoding]::UTF8)
$head = @'
<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
'@
$en = New-Object System.Text.StringBuilder; $ar = New-Object System.Text.StringBuilder
[void]$en.AppendLine($head); [void]$ar.AppendLine($head)
$keys = @{}; $n = 0
function Esc([string]$t) { [System.Security.SecurityElement]::Escape($t.Replace('\n', "`n")) }
for ($i = 0; $i -lt $lines.Length; $i++) {
  if ($lines[$i].StartsWith('#')) {
    $k = $lines[$i].Substring(1).Trim()
    if ($keys.ContainsKey($k)) { throw "Duplicate key: $k" }
    $keys[$k] = 1
    $e = $lines[$i + 1]; $a = $lines[$i + 2]
    if ($e.StartsWith('#') -or $a.StartsWith('#') -or [string]::IsNullOrWhiteSpace($a)) { throw "Key $k needs an English line and an Arabic line" }
    [void]$en.AppendLine("  <data name=`"$k`" xml:space=`"preserve`"><value>$(Esc $e)</value></data>")
    [void]$ar.AppendLine("  <data name=`"$k`" xml:space=`"preserve`"><value>$(Esc $a)</value></data>")
    $n++; $i += 2
  }
}
[void]$en.AppendLine('</root>'); [void]$ar.AppendLine('</root>')
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $root 'WinTweaker\Resources\Ui.resx'), $en.ToString(), $utf8)
[System.IO.File]::WriteAllText((Join-Path $root 'WinTweaker\Resources\Ui.ar.resx'), $ar.ToString(), $utf8)
"Wrote $n texts to Ui.resx and Ui.ar.resx"
