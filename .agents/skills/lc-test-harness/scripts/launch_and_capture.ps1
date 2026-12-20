param(
    [switch]$Build,
    [string]$Profile = "Dev",
    [string]$OutDir = "",
    [string]$WaitForLog = "Main menu loaded (MenuManager.Start).",
    [int]$TimeoutSeconds = 45,
    [int]$SettleMs = 1500,
    [string[]]$Actions = @(),
    [switch]$KeepOpen,
    [int]$Width = 1280,
    [int]$Height = 720,
    [switch]$Fullscreen
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..\..\..")).Path
$gameDir = "C:\Program Files (x86)\Steam\steamapps\common\Lethal Company"
$gameExe = Join-Path $gameDir "Lethal Company.exe"
$profileDir = Join-Path $env:APPDATA "Thunderstore Mod Manager\DataFolder\LethalCompany\profiles\$Profile"
$preloaderDll = Join-Path $profileDir "BepInEx\core\BepInEx.Preloader.dll"
$logFile = Join-Path $profileDir "BepInEx\LogOutput.log"
$ahkExe = "C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe"
$captureScript = Join-Path $scriptDir "capture_window.ps1"
$ahkScript = Join-Path $scriptDir "ahk_drive.ahk"

Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class HarnessWinMove
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
"@

if (-not $OutDir) {
    $OutDir = Join-Path $repoRoot "test-captures\latest"
}
if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

if (-not (Test-Path $gameExe)) { throw "Game exe not found: $gameExe" }
if (-not (Test-Path $preloaderDll)) { throw "BepInEx preloader not found: $preloaderDll" }

if ($Build) {
    Write-Output "[harness] Building BGPTweaks (Debug)..."
    Push-Location $repoRoot
    try {
        & dotnet build -c Debug
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }
}

$existing = Get-Process -Name "Lethal Company" -ErrorAction SilentlyContinue
if ($existing) {
    Write-Warning "[harness] Closing stale Lethal Company process before launch."
    $existing | Stop-Process -Force
    Start-Sleep -Milliseconds 800
}

if (Test-Path $logFile) {
    Remove-Item $logFile -Force -ErrorAction SilentlyContinue
}

$argsList = @(
    "--doorstop-enabled", "true",
    "--doorstop-target-assembly", "`"$preloaderDll`"",
    "-monitor", "1"
)
if (-not $Fullscreen) {
    $argsList += @("-screen-fullscreen", "0", "-screen-width", "$Width", "-screen-height", "$Height")
    $env:BGPTWEAKS_TEST_WINDOW = "${Width}x${Height}"
}
else {
    Remove-Item Env:BGPTWEAKS_TEST_WINDOW -ErrorAction SilentlyContinue
}

$env:SteamAppId = "1966720"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
Write-Output "[harness] Launching Lethal Company (profile='$Profile', mode=$(if ($Fullscreen) { 'fullscreen' } else { "windowed ${Width}x${Height} monitor 1" }))..."
$proc = Start-Process -FilePath $gameExe -ArgumentList ($argsList -join " ") -WorkingDirectory $gameDir -PassThru

try {
    $found = $false
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)

    while ([DateTime]::UtcNow -lt $deadline) {
        if ($proc.HasExited) {
            throw "Lethal Company exited prematurely with code $($proc.ExitCode)."
        }

        if (Test-Path $logFile) {
            $content = Get-Content $logFile -Raw -ErrorAction SilentlyContinue
            if ($content -and $content.Contains($WaitForLog)) {
                $found = $true
                break
            }
        }

        Start-Sleep -Milliseconds 250
    }

    if (-not $found) {
        throw "Timed out after ${TimeoutSeconds}s waiting for log marker: '$WaitForLog'"
    }

    Write-Output "BOOT_TO_MARKER_MS: $($sw.ElapsedMilliseconds)"
    Start-Sleep -Milliseconds $SettleMs

    if (-not $Fullscreen) {
        $proc.Refresh()
        if ($proc.MainWindowHandle -ne [IntPtr]::Zero) {
            $rect = New-Object HarnessWinMove+RECT
            if ([HarnessWinMove]::GetWindowRect($proc.MainWindowHandle, [ref]$rect)) {
                $winW = $rect.Right - $rect.Left
                $winH = $rect.Bottom - $rect.Top
                if ($rect.Left -lt -50 -or $rect.Top -lt -50) {
                    Write-Output "[harness] Moving window from ($($rect.Left),$($rect.Top)) to primary monitor (200,140)..."
                    [HarnessWinMove]::MoveWindow($proc.MainWindowHandle, 200, 140, $winW, $winH, $true) | Out-Null
                    [HarnessWinMove]::SetForegroundWindow($proc.MainWindowHandle) | Out-Null
                    Start-Sleep -Milliseconds 250
                }
            }
        }
    }

    if ($Actions.Count -gt 0) {
        if (-not (Test-Path $ahkExe)) { throw "AutoHotkey v2 not found: $ahkExe" }
        Write-Output "[harness] Running $($Actions.Count) AHK action(s)..."
        $ahkArgs = @("/ErrorStdOut", $ahkScript) + $Actions
        & $ahkExe $ahkArgs | Out-Host
        $ahkExit = $LASTEXITCODE
        if ($ahkExit -ne 0) {
            throw "ahk_drive.ahk failed with exit code $ahkExit"
        }
    }
    else {
        $shotPath = Join-Path $OutDir "01_screen.png"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $captureScript -OutPath $shotPath
        if ($LASTEXITCODE -ne 0) {
            throw "capture_window.ps1 failed with exit code $LASTEXITCODE"
        }
    }
}
finally {
    Remove-Item Env:BGPTWEAKS_TEST_WINDOW -ErrorAction SilentlyContinue

    if (-not $KeepOpen) {
        $running = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
        if ($running) {
            Write-Output "[harness] Closing Lethal Company..."
            $null = $running.CloseMainWindow()
            if (-not $running.WaitForExit(3000)) {
                $running | Stop-Process -Force
            }
        }
    }
    else {
        Write-Output "[harness] Leaving Lethal Company running (-KeepOpen)."
    }

    Write-Output "---FILTERED_LOG---"
    if (Test-Path $logFile) {
        Select-String -Path $logFile -Pattern "BGPTweaks|FastBoot|TestingSlot|SettingsSync|Error|Exception|NullReferenceException" |
            ForEach-Object { $_.Line }
    }
    else {
        Write-Output "(LogOutput.log not found)"
    }
}
