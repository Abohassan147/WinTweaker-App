# Builds the app icon files from the generated artwork:
#   WinTweaker\Assets\gen\app-icon-1024.png  ->  WinTweaker\Assets\app.ico (16..256 px) + AppIcon.png (256 px)
# and converts the two background images to compact JPEG files.
# Run:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'WinTweaker\Assets'
$src = [System.Drawing.Bitmap]::FromFile((Join-Path $assets 'gen\app-icon-1024.png'))

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = $r * 2
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure(); return $p
}

# 1) Cut the tile out with a clean, anti-aliased rounded square (the generated image has a ragged edge),
#    and let it fill the canvas with a small margin.
$tile = New-Object System.Drawing.RectangleF 52, 54, 920, 922      # the clean inner part of the artwork
$master = New-Object System.Drawing.Bitmap 1024, 1024, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($master)
$g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
$g.Clear([System.Drawing.Color]::Transparent)
$margin = 36
$dest = New-Object System.Drawing.RectangleF $margin, $margin, (1024 - 2 * $margin), (1024 - 2 * $margin)
$path = New-RoundedPath $dest.X $dest.Y $dest.Width $dest.Height 214
$g.SetClip($path)
$g.DrawImage($src, $dest, $tile, [System.Drawing.GraphicsUnit]::Pixel)
$g.ResetClip()
# re-draw the outline once more with a brush sampled from the image edge would over-engineer it; the AA clip is enough at icon sizes
$g.Dispose(); $src.Dispose()

function Resize([System.Drawing.Bitmap]$bmp, [int]$size) {
  $out = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $gg = [System.Drawing.Graphics]::FromImage($out)
  $gg.InterpolationMode = 'HighQualityBicubic'; $gg.SmoothingMode = 'AntiAlias'; $gg.PixelOffsetMode = 'HighQuality'; $gg.CompositingQuality = 'HighQuality'
  $gg.Clear([System.Drawing.Color]::Transparent)
  $gg.DrawImage($bmp, 0, 0, $size, $size); $gg.Dispose(); return $out
}

(Resize $master 256).Save((Join-Path $assets 'AppIcon.png'), [System.Drawing.Imaging.ImageFormat]::Png)

# 2) Multi-size .ico (PNG-compressed entries)
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { $ms = New-Object System.IO.MemoryStream; $b = Resize $master $s; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray() }
$ico = New-Object System.IO.MemoryStream; $w = New-Object System.IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $len = $images[$i].Length
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
  $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
[System.IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $ico.ToArray())
$master.Dispose()

# 3) Backgrounds as JPEG (small files)
$jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
$ep = New-Object System.Drawing.Imaging.EncoderParameters 1
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 90L
foreach ($n in 'dark', 'light') {
  $b = [System.Drawing.Bitmap]::FromFile((Join-Path $assets "gen\app-background-$n.png"))
  $b.Save((Join-Path $assets "Background-$n.jpg"), $jpeg, $ep); $b.Dispose()
}
Get-ChildItem $assets -File | Where-Object Name -match 'app\.ico|AppIcon|Background' | Select-Object Name, Length
