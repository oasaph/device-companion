param(
    [string]$Title = 'Device Companion',
    [Parameter(Mandatory = $true)][string]$Output
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('DeviceCompanion.Assets.WindowCapture' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DeviceCompanion.Assets
{
    public static class WindowCapture
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        // Physical pixels make the PNG a 1:1 capture instead of a scaled-down preview.
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int command);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr hWnd);
    }
}
'@
}
$native = [DeviceCompanion.Assets.WindowCapture]
[void]$native::SetProcessDPIAware()
$handle = [IntPtr]::Zero
$process = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq $Title } | Select-Object -First 1
if ($process -and $process.MainWindowHandle -ne [IntPtr]::Zero) { $handle = $process.MainWindowHandle }
if ($handle -eq [IntPtr]::Zero) {
    # A hosted window does not always surface as MainWindowTitle, so fall back to a title scan.
    $state = [hashtable]::Synchronized(@{ Title = $Title; Found = [IntPtr]::Zero })
    $callback = [DeviceCompanion.Assets.WindowCapture+EnumWindowsProc]{
        param([IntPtr]$candidate, [IntPtr]$unused)
        if (-not [DeviceCompanion.Assets.WindowCapture]::IsWindowVisible($candidate)) { return $true }
        $length = [DeviceCompanion.Assets.WindowCapture]::GetWindowTextLength($candidate)
        if ($length -le 0) { return $true }
        $buffer = New-Object Text.StringBuilder ($length + 1)
        [void][DeviceCompanion.Assets.WindowCapture]::GetWindowText($candidate, $buffer, $buffer.Capacity)
        if ($buffer.ToString() -eq $state.Title) { $state.Found = $candidate; return $false }
        return $true
    }
    [void]$native::EnumWindows($callback, [IntPtr]::Zero)
    $handle = $state.Found
}
if ($handle -eq [IntPtr]::Zero) {
    [Console]::Error.WriteLine("No visible window titled '$Title' is open.")
    exit 1
}
# SW_RESTORE also raises a minimized window without changing its size or the session DPI settings.
if ($native::IsIconic($handle)) { [void]$native::ShowWindow($handle, 9) }
[void]$native::SetForegroundWindow($handle)
Start-Sleep -Milliseconds 400
$rect = New-Object DeviceCompanion.Assets.WindowCapture+RECT
if (-not $native::GetClientRect($handle, [ref]$rect)) {
    [Console]::Error.WriteLine("Could not read the client rectangle of window 0x{0:x}." -f $handle.ToInt64())
    exit 1
}
$width = $rect.Right - $rect.Left
$height = $rect.Bottom - $rect.Top
if ($width -le 0 -or $height -le 0) {
    [Console]::Error.WriteLine("Window 0x{0:x} has an empty client area ({1}x{2})." -f $handle.ToInt64(), $width, $height)
    exit 1
}
$origin = New-Object DeviceCompanion.Assets.WindowCapture+POINT
if (-not $native::ClientToScreen($handle, [ref]$origin)) {
    [Console]::Error.WriteLine("Could not map the client origin of window 0x{0:x} to the screen." -f $handle.ToInt64())
    exit 1
}
$target = if ([IO.Path]::IsPathRooted($Output)) { [IO.Path]::GetFullPath($Output) }
    else { [IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $Output)) }
$directory = Split-Path $target -Parent
if ($directory -and -not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }
$bitmap = New-Object Drawing.Bitmap $width, $height
$graphics = [Drawing.Graphics]::FromImage($bitmap)
try {
    $graphics.CopyFromScreen($origin.X, $origin.Y, 0, 0, (New-Object Drawing.Size $width, $height))
    $bitmap.Save($target, [Drawing.Imaging.ImageFormat]::Png)
} finally {
    $graphics.Dispose(); $bitmap.Dispose()
}
Write-Output ("Captured {0}x{1} client pixels to {2}" -f $width, $height, $target)
