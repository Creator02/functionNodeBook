Add-Type -AssemblyName System.Drawing
$sourcePath = Join-Path $PSScriptRoot 'FileManagerTool-source.png'
$sourceImage = [System.Drawing.Image]::FromFile($sourcePath)
$frames = @()
try {
    foreach ($size in @(16, 24, 32, 48, 64, 128, 256, 512)) {
        $bitmap = New-Object System.Drawing.Bitmap($size, $size)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage($sourceImage, 0, 0, $size, $size)
            if ($size -eq 512) {
                $bitmap.Save((Join-Path $PSScriptRoot 'FileManagerTool.png'), [System.Drawing.Imaging.ImageFormat]::Png)
            } else {
                $stream = New-Object System.IO.MemoryStream
                try { $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png); $frames += [PSCustomObject]@{ Size=$size; Bytes=$stream.ToArray() } }
                finally { $stream.Dispose() }
            }
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
} finally { $sourceImage.Dispose() }
$iconPath = Join-Path $PSScriptRoot 'FileManagerTool.ico'
$output = [System.IO.File]::Create($iconPath)
$writer = New-Object System.IO.BinaryWriter($output)
try {
    $writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = if ($frame.Size -eq 256) { 0 } else { $frame.Size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension); $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([UInt16]1); $writer.Write([UInt16]32); $writer.Write([UInt32]$frame.Bytes.Length); $writer.Write([UInt32]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
} finally { $writer.Dispose(); $output.Dispose() }
