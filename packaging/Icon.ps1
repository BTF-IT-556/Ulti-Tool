$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
Add-Type -AssemblyName System.Drawing
$src=[Drawing.Image]::FromFile("$PWD\assets\UT.png")
$frames=@{}
$sizes=@(16,20,24,32,40,48,64,128,256)
foreach($size in $sizes){
 $bitmap=[Drawing.Bitmap]::new($size,$size)
 $g=[Drawing.Graphics]::FromImage($bitmap)
 $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
 $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
 $g.DrawImage($src,0,0,$size,$size)
 $g.Dispose()
 $stream=[IO.MemoryStream]::new()
 $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
 $frames[$size]=$stream.ToArray()
 $stream.Dispose()
 $bitmap.Dispose()
}
$src.Dispose()
$w=[IO.BinaryWriter]::new([IO.File]::Create("$PWD\assets\favicon.ico"))
try {
 $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$sizes.Count)
 $offset=6+16*$sizes.Count
 foreach($size in $sizes){
  $w.Write([byte]($size%256)); $w.Write([byte]($size%256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([int]$frames[$size].Length); $w.Write([int]$offset); $offset+=$frames[$size].Length
 }
 foreach($size in $sizes){$w.Write([byte[]]$frames[$size])}
} finally { $w.Dispose() }
