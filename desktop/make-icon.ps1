# Regenerate the application icon. Every frame is drawn from the same scalable paths.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-FlowFrame([int]$Size) {
    $source = [System.Drawing.Bitmap]::new(1024, 1024)
    $draw = [System.Drawing.Graphics]::FromImage($source)
    $draw.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $draw.ScaleTransform(4, 4)
    $tile = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $tile.AddArc(4, 4, 114, 114, 180, 90)
    $tile.AddArc(138, 4, 114, 114, 270, 90)
    $tile.AddArc(138, 138, 114, 114, 0, 90)
    $tile.AddArc(4, 138, 114, 114, 90, 90)
    $tile.CloseFigure()
    $small = $Size -le 24
    $face = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(32, 32, 32))
    $edgeWidth = if ($small) { 6 } else { 3 }
    $edge = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(74, 74, 74), $edgeWidth)
    $draw.FillPath($face, $tile)
    $draw.DrawPath($edge, $tile)
    $tile.Dispose()
    $face.Dispose()
    $edge.Dispose()

    # Thicken the branches at notification-area sizes to preserve their separation.
    $width = if ($small) { 32 } else { 26 }
    $baseTone = if ($small) { 177 } else { 155 }
    $primary = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(249, 249, 249), $width)
    $secondary = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb($baseTone, $baseTone, $baseTone), $width)
    foreach ($pen in $primary, $secondary) {
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    }
    $draw.DrawBezier($secondary, 47, 192, 99, 192, 91, 128, 141, 128)
    $draw.DrawBezier($primary, 47, 64, 99, 64, 91, 128, 141, 128)
    $draw.DrawLine($primary, 141, 128, 205, 128)
    $draw.DrawLines($primary, [System.Drawing.Point[]]@(
        [System.Drawing.Point]::new(161, 80),
        [System.Drawing.Point]::new(209, 128),
        [System.Drawing.Point]::new(161, 176)))
    $secondary.Dispose()
    $primary.Dispose()
    $draw.Dispose()

    $bitmap = [System.Drawing.Bitmap]::new($Size, $Size)
    $render = [System.Drawing.Graphics]::FromImage($bitmap)
    $render.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $render.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $render.DrawImage($source, 0, 0, $Size, $Size)
    $render.Dispose()
    $source.Dispose()
    $png = [System.IO.MemoryStream]::new()
    $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    $bytes = $png.ToArray()
    $png.Dispose()
    return ,$bytes
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$frames = foreach ($size in $sizes) { New-FlowFrame $size }
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PSScriptRoot 'FlowMerge.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $edge = [byte]($sizes[$i] % 256)
        $writer.Write($edge)
        $writer.Write($edge)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($bytes in $frames) { $writer.Write([byte[]]$bytes) }
} finally {
    $writer.Dispose()
}
