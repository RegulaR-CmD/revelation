Add-Type -AssemblyName System.Drawing
$icon = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PWD 'Source\Revelation.ico')))
$sizes = 16,20,24,32,40,48,64,96,128,256
$icon.Write([uint16]0); $icon.Write([uint16]1); $icon.Write([uint16]$sizes.Count)
$entries = [System.Collections.Generic.List[byte[]]]::new()
$pos = 6+16*$sizes.Count
foreach($size in $sizes){
 $bmp=[System.Drawing.Bitmap]::new($size,$size)
 $g=[System.Drawing.Graphics]::FromImage($bmp)
 $g.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
 $g.ScaleTransform($size/128,$size/128)
 $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
 $path.AddArc(2,2,64,64,180,90); $path.AddArc(62,2,64,64,270,90); $path.AddArc(62,62,64,64,0,90); $path.AddArc(2,62,64,64,90,90); $path.CloseFigure()
 $g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(12,18,18)),$path)
 $g.FillPolygon([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(57,228,166)),[System.Drawing.Point[]]@('21,34','45,19','90,19','66,43','45,43','45,82','21,106'))
 $g.FillPolygon([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(16,175,123)),[System.Drawing.Point[]]@('93,22','108,40','108,55','81,76','105,106','75,106','51,73','84,46'))
 $g.FillPolygon([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(107,244,192)),[System.Drawing.Point[]]@('51,73','84,46','93,22','108,40','108,55','81,76'))
 $m=[System.IO.MemoryStream]::new()
 $bmp.Save($m,[System.Drawing.Imaging.ImageFormat]::Png)
 $entries.Add($m.ToArray())
 $icon.Write([byte]($size%256));$icon.Write([byte]($size%256));$icon.Write([uint16]0);$icon.Write([uint16]1);$icon.Write([uint16]32)
 $icon.Write([uint32]$m.Length); $icon.Write([uint32]$pos)
 $pos+=$m.Length
 $m.Dispose();$g.Dispose();$bmp.Dispose()
}
foreach($entry in $entries){$icon.Write($entry)}
$icon.Dispose()
