$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$directory = Join-Path $repositoryRoot 'assets'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$images = @()
foreach ($size in @(16,24,32,48,64,128,256)) {
    $bitmap = New-Object Drawing.Bitmap $size,$size
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.ScaleTransform(($size/64.0),($size/64.0))
    $body = New-Object Drawing.Drawing2D.GraphicsPath
    # Original top-view vector informed by IF603 photos, not a traced logo or product bitmap.
    # The angular nose is narrower than the rounded rear, with a slight waist below the clicks.
    $body.AddLine(22,4,28,3)
    $body.AddLine(28,3,36,3)
    $body.AddLine(36,3,42,4)
    $body.AddLine(42,4,49,13)
    $body.AddBezier(49,13,50,20,47,25,48,31)
    $body.AddBezier(48,31,49,36,53,43,52,48)
    $body.AddBezier(52,48,51,57,44,61,32,61)
    $body.AddBezier(32,61,20,61,13,57,12,48)
    $body.AddBezier(12,48,11,43,15,36,16,31)
    $body.AddBezier(16,31,17,25,14,20,15,13)
    $body.AddLine(15,13,22,4)
    $body.CloseFigure()
    $channel = New-Object Drawing.Drawing2D.GraphicsPath
    $channel.AddLine(27.5,4,36.5,4)
    $channel.AddLine(36.5,4,35.5,29)
    $channel.AddLine(35.5,29,28.5,29)
    $channel.CloseFigure()
    $roller = New-Object Drawing.Drawing2D.GraphicsPath
    $roller.AddArc(29.5,9,5,5,180,180)
    $roller.AddArc(29.5,15,5,5,0,180)
    $roller.CloseFigure()
    $fill = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(20,94,113))
    $edge = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(118,233,209)),2.5
    $line = New-Object Drawing.Pen ([Drawing.Color]::White),2.5
    $recess = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(10,40,49))
    $wheel = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,207,109))
    $stream = New-Object IO.MemoryStream
    try {
        $graphics.FillPath($fill,$body)
        $graphics.DrawPath($edge,$body)
        # Separate angular click panels lead into the long recessed center channel.
        $graphics.DrawLine($line,15.5,24,25,29)
        $graphics.DrawLine($line,25,29,28.5,26)
        $graphics.DrawLine($line,35.5,26,39,29)
        $graphics.DrawLine($line,39,29,48.5,24)
        $graphics.FillPath($recess,$channel)
        $graphics.FillPath($wheel,$roller)
        # Side controls disappear at the smallest sizes rather than becoming visual noise.
        if ($size -ge 48) {
            $graphics.DrawLine($edge,18,25,18.5,30)
            $graphics.DrawLine($edge,18.5,34,16.5,39)
        }
        $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
        $images += ,$stream.ToArray()
    } finally {
        $stream.Dispose(); $wheel.Dispose(); $recess.Dispose(); $line.Dispose(); $edge.Dispose(); $fill.Dispose(); $roller.Dispose(); $channel.Dispose(); $body.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
    }
}
$file = [IO.File]::Create((Join-Path $directory 'device-companion.ico'))
$writer = New-Object IO.BinaryWriter $file
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
    $offset = 6 + 16*$images.Count
    $sizes = @(16,24,32,48,64,128,256)
    for ($i=0;$i -lt $images.Count;$i++) {
        $dimension = if ($sizes[$i] -eq 256) {0} else {$sizes[$i]}
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
} finally { $writer.Dispose(); $file.Dispose() }
Write-Output 'Generated assets\device-companion.ico (16–256 px)'
