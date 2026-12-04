param(
    [Parameter(Mandatory = $true)][string]$Screenshot,
    [string]$Output = 'docs/images/social-preview.png'
)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Compose the social preview on Windows; System.Drawing text rendering is GDI+ only.' }
Add-Type -AssemblyName System.Drawing
$source = [IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $Screenshot))
if (-not (Test-Path -LiteralPath $source)) { throw "Screenshot not found: $source" }
$target = [IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $Output))
$directory = Split-Path $target -Parent
if ($directory -and -not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }
$canvasWidth = 1280; $canvasHeight = 640
$left = 96; $rightMargin = 56; $gutter = 32
$titleTop = 88; $subtitleTop = 170; $factTop = 250
$background = [Drawing.ColorTranslator]::FromHtml('#142D38')
$accent = [Drawing.ColorTranslator]::FromHtml('#146D65')
$titleInk = [Drawing.ColorTranslator]::FromHtml('#E6EFF0')
$subtitleInk = [Drawing.ColorTranslator]::FromHtml('#9FB8BC')
$factInk = [Drawing.ColorTranslator]::FromHtml('#7FA6A6')
$border = [Drawing.ColorTranslator]::FromHtml('#30645F')
# The title is one line at 56 px, so the text column is measured from it and the
# screenshot takes the remaining width, at most 520 px tall.
$maxScreenshotHeight = 520
$minimumTextColumn = 470
$canvas = New-Object Drawing.Bitmap $canvasWidth, $canvasHeight
$graphics = [Drawing.Graphics]::FromImage($canvas)
$shot = [Drawing.Image]::FromFile($source)
$titleFont = New-Object Drawing.Font (New-Object Drawing.FontFamily 'Segoe UI Semibold'), 56, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$subtitleFont = New-Object Drawing.Font (New-Object Drawing.FontFamily 'Segoe UI'), 24, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$factFont = New-Object Drawing.Font (New-Object Drawing.FontFamily 'Segoe UI'), 20, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$titleBrush = New-Object Drawing.SolidBrush $titleInk
$subtitleBrush = New-Object Drawing.SolidBrush $subtitleInk
$factBrush = New-Object Drawing.SolidBrush $factInk
$accentBrush = New-Object Drawing.SolidBrush $accent
$borderPen = New-Object Drawing.Pen $border, 1
$separator = [string][char]0x00B7
try {
    $graphics.Clear($background)
    $graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $title = 'Device Companion'
    $titleWidth = $graphics.MeasureString($title, $titleFont).Width
    $textColumn = [int][Math]::Ceiling([Math]::Max($minimumTextColumn, $titleWidth + 24))
    $available = $canvasWidth - $left - $rightMargin - $textColumn - $gutter
    $ratio = $shot.Width / $shot.Height
    $height = [int][Math]::Round([Math]::Min($maxScreenshotHeight, $available / $ratio))
    $width = [int][Math]::Round($height * $ratio)
    $imageX = $canvasWidth - $width - $rightMargin
    $imageY = [int][Math]::Round(($canvasHeight - $height) / 2)
    $graphics.FillRectangle($accentBrush, $left - 40, $titleTop + 8, 8, 150)
    $graphics.DrawString($title, $titleFont, $titleBrush, [single]$left, [single]$titleTop)
    $graphics.DrawString(
        'Open-source peripheral companion for the Hrebos Osiris IF-603 and Logitech G535',
        $subtitleFont, $subtitleBrush,
        (New-Object Drawing.RectangleF ([single]$left), ([single]$subtitleTop), ([single]$textColumn), ([single]($factTop - $subtitleTop - 8))))
    $graphics.DrawString(
        ('Windows & Linux ' + $separator + ' Local-first ' + $separator + ' AGPL-3.0'),
        $factFont, $factBrush,
        (New-Object Drawing.RectangleF ([single]$left), ([single]$factTop), ([single]$textColumn), ([single]70)))
    $box = New-Object Drawing.Rectangle $imageX, $imageY, $width, $height
    $graphics.DrawImage($shot, $box)
    $graphics.DrawRectangle($borderPen, $box)
    $canvas.Save($target, [Drawing.Imaging.ImageFormat]::Png)
} finally {
    $borderPen.Dispose(); $accentBrush.Dispose(); $factBrush.Dispose(); $subtitleBrush.Dispose(); $titleBrush.Dispose()
    $factFont.Dispose(); $subtitleFont.Dispose(); $titleFont.Dispose(); $shot.Dispose(); $graphics.Dispose(); $canvas.Dispose()
}
$size = (Get-Item -LiteralPath $target).Length
Write-Output ("Composed {0}x{1} social preview ({2} bytes) at {3}" -f $canvasWidth, $canvasHeight, $size, $target)
if ($size -gt 1048576) {
    [Console]::Error.WriteLine("Social preview is $size bytes; GitHub accepts at most 1048576.")
    exit 1
}
