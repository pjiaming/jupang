$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$path = Join-Path $root 'src\Jupang\Assets\Jupang.ico'
$images = @()
$bits = @()
$sizes = @(16, 32, 48, 256)
foreach ($size in $sizes) {
    $bitmap = New-Object Drawing.Bitmap($size, $size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.ScaleTransform($size / 28.0, $size / 28.0)
    $pen = New-Object Drawing.Pen([Drawing.Color]::FromArgb(0, 120, 212), 2.4)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $graphics.DrawLines($pen, [Drawing.PointF[]]@((New-Object Drawing.PointF(9,4)), (New-Object Drawing.PointF(3,4)), (New-Object Drawing.PointF(3,19))))
    $graphics.DrawLines($pen, [Drawing.PointF[]]@((New-Object Drawing.PointF(19,24)), (New-Object Drawing.PointF(25,24)), (New-Object Drawing.PointF(25,9))))
    $graphics.DrawLine($pen, 8, 11, 20, 11)
    $graphics.DrawLine($pen, 8, 16, 16, 16)
    $stream = New-Object IO.MemoryStream
    if ($size -eq 256) {
        $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
        $images += ,$stream.ToArray()
        $bits += 32
    } else {
        # ICO uses a bottom-up 32-bit DIB plus a padded 1-bit transparency mask.
        $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Bmp)
        $bmp = $stream.ToArray()
        $pixels = [BitConverter]::ToInt32($bmp, 10)
        $colorBytes = $size * $size * 4
        $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
        $mask = New-Object byte[] ($maskStride * $size)
        for ($y = 0; $y -lt $size; $y++) {
            for ($x = 0; $x -lt $size; $x++) {
                if ($bitmap.GetPixel($x, $size - 1 - $y).A -eq 0) {
                    $index = $y * $maskStride + [int][Math]::Floor($x / 8.0)
                    $mask[$index] = $mask[$index] -bor (0x80 -shr ($x % 8))
                }
            }
        }
        $dib = New-Object IO.MemoryStream
        $body = New-Object IO.BinaryWriter($dib)
        $body.Write([uint32]40)
        $body.Write([int32]$size); $body.Write([int32]($size * 2))
        $body.Write([uint16]1); $body.Write([uint16]32)
        $body.Write([uint32]0); $body.Write([uint32]($colorBytes + $mask.Length))
        $body.Write([uint32]0); $body.Write([uint32]0)
        $body.Write([uint32]0); $body.Write([uint32]0)
        $body.Write($bmp, $pixels, $colorBytes)
        $body.Write([byte[]]$mask)
        $images += ,$dib.ToArray()
        $bits += 32
        $body.Dispose()
    }
    $stream.Dispose()
    $pen.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}
$writer = New-Object IO.BinaryWriter([IO.File]::Create($path))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $paletteCount = if ($bits[$i] -lt 8) { [Math]::Pow(2, $bits[$i]) } else { 0 }
        $writer.Write([byte]$paletteCount); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]$bits[$i])
        $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($data in $images) { $writer.Write([byte[]]$data) }
} finally { $writer.Dispose() }
