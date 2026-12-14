Add-Type -AssemblyName System.Drawing
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()
foreach ($size in $sizes) {
    $bitmap = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($size / 256.0, $size / 256.0)
    $purple = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#7c3aed'))
    $white = [Drawing.SolidBrush]::new([Drawing.Color]::White)
    $fold = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#ddd0fc'))
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(8, 8, 108, 108, 180, 90)
    $path.AddArc(140, 8, 108, 108, 270, 90)
    $path.AddArc(140, 140, 108, 108, 0, 90)
    $path.AddArc(8, 140, 108, 108, 90, 90)
    $path.CloseFigure()
    $g.FillPath($purple, $path)
    $paper = [Drawing.Drawing2D.GraphicsPath]::new()
    $paper.AddLines([Drawing.PointF[]]@([Drawing.PointF]::new(66,48),[Drawing.PointF]::new(162,48),[Drawing.PointF]::new(190,76),[Drawing.PointF]::new(190,190)))
    $paper.AddArc(154,172,36,36,0,90)
    $paper.AddLine(172,208,66,208)
    $paper.AddArc(48,172,36,36,90,90)
    $paper.AddLine(48,190,48,66)
    $paper.AddArc(48,48,36,36,180,90)
    $paper.CloseFigure()
    $g.FillPath($white, $paper)
    $g.FillPolygon($fold, [Drawing.PointF[]]@([Drawing.PointF]::new(162,48),[Drawing.PointF]::new(162,76),[Drawing.PointF]::new(190,76)))
    $pen = [Drawing.Pen]::new($purple,12)
    $pen.StartCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($pen,77,105,155,105)
    $g.DrawLine($pen,77,132,155,132)
    $g.DrawLine($pen,77,159,125,159)
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $images += ,$stream.ToArray()
    $stream.Dispose(); $pen.Dispose(); $paper.Dispose(); $path.Dispose(); $fold.Dispose(); $white.Dispose(); $purple.Dispose(); $g.Dispose(); $bitmap.Dispose()
}
$target = [IO.File]::Create((Join-Path $PSScriptRoot 'icon.ico'))
$writer = [IO.BinaryWriter]::new($target)
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([UInt16]1); $writer.Write([UInt16]32); $writer.Write([UInt32]$images[$i].Length); $writer.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Dispose()
