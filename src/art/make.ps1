# logo-original.png -> logo.png (cropped to the black frame) , its version without the black plate, the example mod picture and icon.ico (the icon keeps the plate: white letters vanish on a light desktop)
Add-Type -AssemblyName System.Drawing
$here = $PSScriptRoot
$src = New-Object Drawing.Bitmap "$here\logo-original.png"
$l = $src.Width; $t = $src.Height; $r = 0; $b = 0
for ($y = 0; $y -lt $src.Height; $y++) { for ($x = 0; $x -lt $src.Width; $x++) {
  $c = $src.GetPixel($x, $y)
  if ($c.A -gt 200 -and $c.R -lt 60) { if ($x -lt $l) { $l = $x }; if ($x -gt $r) { $r = $x }; if ($y -lt $t) { $t = $y }; if ($y -gt $b) { $b = $y } } } }
"corner alpha: $($src.GetPixel(0,0).A), frame: $l,$t - $r,$b"
function Draw([int]$w, [int]$h, $parts) {       # parts: source rect, target rect
  $o = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($o); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([Drawing.Color]::Black)
  foreach ($p in $parts) { $cut = $src.Clone($p[0], $src.PixelFormat); $g.DrawImage($cut, $p[1]); $cut.Dispose() }     # cut first, or neighbours bleed in
  $g.Dispose(); $o }
$frame = [Drawing.RectangleF]::FromLTRB($l + 1, $t + 1, $r, $b)
# Logo without the black plate: white letters, how dark the pixel is decides how transparent it becomes
$clear = New-Object Drawing.Bitmap 1113, 499, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)       # tight around the letters
for ($y = 0; $y -lt 499; $y++) { for ($x = 0; $x -lt 1113; $x++) {
  $c = $src.GetPixel($x + 94, $y + 86); $clear.SetPixel($x, $y, [Drawing.Color]::FromArgb([int]($c.A * $c.R / 255), 255, 255, 255)) } }
$clear.Save("$here\logo-transparent.png")
function Put([int]$w, [int]$h, [Drawing.Rectangle]$at, [string]$file) {
  $o = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($o); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
  $g.DrawImage($clear, $at); $g.Dispose(); $o.Save($file); $o }
$logo = Put 580 260 ([Drawing.Rectangle]::new(0, 0, 580, 260)) "$here\logo.png"
# the example mod puts the same logo in place of the game's one
(Put 1221 1273 ([Drawing.Rectangle]::new(50, 310, 1121, 503)) "$here\..\..\FrontLoader\mods\example-picture\files\Assets\UI\ground_in_flames_logo.png").Dispose()

$F = [Drawing.RectangleF]::FromLTRB(98, 91, 280, 346); $Lt = [Drawing.RectangleF]::FromLTRB(94, 376, 228, 581)     # letters F and L
$images = foreach ($s in 16, 20, 24, 32, 40, 48, 64, 256) {
  if ($s -eq 256) { $i = Draw 256 256 @(, @($frame, [Drawing.RectangleF]::new(4, 70.5, 248, 115))) }
  else { $h = $s * 0.72; $y = ($s - $h) / 2; $i = Draw $s $s @(@($F, [Drawing.RectangleF]::new($s * 0.07, $y, $s * 0.43, $h)), @($Lt, [Drawing.RectangleF]::new($s * 0.56, $y, $s * 0.38, $h))) }
  $m = New-Object IO.MemoryStream
  if ($s -eq 256) { $i.Save($m, [Drawing.Imaging.ImageFormat]::Png) }
  else {                                        # small sizes as plain bitmaps: old Windows code cannot read PNG there
    $w = New-Object IO.BinaryWriter $m
    foreach ($v in 40, $s, ($s * 2)) { $w.Write([int]$v) }; $w.Write([int16]1); $w.Write([int16]32); foreach ($v in 0, 0, 0, 0, 0, 0) { $w.Write([int]$v) }
    for ($yy = $s - 1; $yy -ge 0; $yy--) { for ($xx = 0; $xx -lt $s; $xx++) { $w.Write($i.GetPixel($xx, $yy).ToArgb()) } }
    $w.Write((New-Object byte[] ([int]([Math]::Ceiling($s / 32) * 4 * $s)))); $w.Flush() }
  , @($s, $m.ToArray()) }
$o = New-Object IO.BinaryWriter ([IO.File]::Create("$here\icon.ico"))
$o.Write([int16]0); $o.Write([int16]1); $o.Write([int16]$images.Count); $at = 6 + 16 * $images.Count
foreach ($i in $images) { $z = [byte]($i[0] % 256); $o.Write($z); $o.Write($z); $o.Write([int16]0); $o.Write([int16]1); $o.Write([int16]32); $o.Write([int]$i[1].Length); $o.Write([int]$at); $at += $i[1].Length }
foreach ($i in $images) { $o.Write([byte[]]$i[1]) }; $o.Close()
# preview
$p = New-Object Drawing.Bitmap 700, 270; $g = [Drawing.Graphics]::FromImage($p); $g.Clear([Drawing.Color]::FromArgb(90, 110, 130)); $x = 6
foreach ($s in 16, 24, 32, 48, 64) { $ic = New-Object Drawing.Icon "$here\icon.ico", $s, $s; $g.DrawIcon($ic, $x, 10); $x += $s + 12 }; $g.DrawImage($logo, 6, 100, 289, 134); $p.Save($args[0])
