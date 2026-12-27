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
    $navy = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(20, 35, 55))
    $draw.FillPath($navy, $tile)
    $tile.Dispose()
    $navy.Dispose()

    $width = if ($Size -le 24) { 33 } else { 29 }
    $mint = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(80, 227, 176), $width)
    $iris = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(146, 163, 255), $width)
    foreach ($pen in $mint, $iris) {
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    }
    $draw.DrawBezier($iris, 48, 191, 102, 191, 93, 128, 146, 128)
    $draw.DrawBezier($mint, 48, 65, 102, 65, 93, 128, 146, 128)
    $draw.DrawLine($mint, 146, 128, 204, 128)
    $draw.DrawLines($mint, [System.Drawing.Point[]]@(
        [System.Drawing.Point]::new(162, 81),
        [System.Drawing.Point]::new(209, 128),
        [System.Drawing.Point]::new(162, 175)))
    $iris.Dispose()
    $mint.Dispose()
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
