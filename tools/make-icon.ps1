# Generates src\dove.ico from Art.Logo (the same drawing used in the window).
# Usage (Windows PowerShell 5.1): powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
param([string]$Exe = "$PSScriptRoot\..\dist\Dove.exe", [string]$Out = "$PSScriptRoot\..\src\dove.ico")
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$art = $asm.GetType('Dove.Art')
$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) {
  $bmp = $art::Logo($s); $ms = New-Object IO.MemoryStream
  $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); , $ms.ToArray()
}
$fs = [IO.File]::Create($Out); $w = New-Object IO.BinaryWriter($fs)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
  $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
  $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"Written: $Out"
