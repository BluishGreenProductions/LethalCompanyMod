param(
    [Parameter(Mandatory = $true)]
    [string]$OutPath,
    [string]$ProcessName = "Lethal Company"
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class WinCaptureNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
"@

[WinCaptureNative]::SetProcessDPIAware() | Out-Null

$proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
if (-not $proc) {
    throw "No visible window found for process '$ProcessName'."
}

$hwnd = $proc.MainWindowHandle
if ([WinCaptureNative]::IsIconic($hwnd)) {
    [WinCaptureNative]::ShowWindow($hwnd, 9) | Out-Null # SW_RESTORE
    Start-Sleep -Milliseconds 150
}

[WinCaptureNative]::SetForegroundWindow($hwnd) | Out-Null
Start-Sleep -Milliseconds 120

$clientRect = New-Object WinCaptureNative+RECT
$okClient = [WinCaptureNative]::GetClientRect($hwnd, [ref]$clientRect)
$origin = New-Object WinCaptureNative+POINT
$okScreen = [WinCaptureNative]::ClientToScreen($hwnd, [ref]$origin)

$width = $clientRect.Right - $clientRect.Left
$height = $clientRect.Bottom - $clientRect.Top

if (-not ($okClient -and $okScreen -and $width -gt 0 -and $height -gt 0)) {
    $winRect = New-Object WinCaptureNative+RECT
    [WinCaptureNative]::GetWindowRect($hwnd, [ref]$winRect) | Out-Null
    $origin.X = $winRect.Left
    $origin.Y = $winRect.Top
    $width = $winRect.Right - $winRect.Left
    $height = $winRect.Bottom - $winRect.Top
}

if ($width -le 0 -or $height -le 0) {
    throw "Invalid window dimensions: ${width}x${height}"
}

$dir = Split-Path -Parent $OutPath
if ($dir -and -not (Test-Path $dir)) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
}

$bmp = New-Object System.Drawing.Bitmap($width, $height)
$gfx = [System.Drawing.Graphics]::FromImage($bmp)
try {
    $gfx.CopyFromScreen($origin.X, $origin.Y, 0, 0, (New-Object System.Drawing.Size($width, $height)))
    $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
}
finally {
    $gfx.Dispose()
    $bmp.Dispose()
}

Write-Output "CAPTURED: $OutPath (${width}x${height})"
