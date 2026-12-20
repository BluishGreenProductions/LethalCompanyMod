---
name: lc-test-harness
description: >-
  Builds BGPTweaks, launches Lethal Company using the Thunderstore Dev profile via Doorstop 4.5.0,
  drives UI interactions with AutoHotkey v2, captures PNG screenshots of the game client area,
  prints filtered BepInEx LogOutput.log results, and closes the game cleanly. Use this skill
  when asked to launch Lethal Company, run automated in-game smoke or UI tests, verify menu
  layouts, or inspect mod behavior with screenshots.
---

# Lethal Company Test Harness (`lc-test-harness`)

Automates build → launch → drive UI → capture screenshot → check logs → exit for the **BGPTweaks** mod.

## Local Environment Paths
- **Game executable**: `C:\Program Files (x86)\Steam\steamapps\common\Lethal Company\Lethal Company.exe` (Steam App ID `1966720`, Doorstop `4.5.0`)
- **Default Thunderstore profile**: `Dev` (`%APPDATA%\Thunderstore Mod Manager\DataFolder\LethalCompany\profiles\Dev`)
- **Log file**: `<Profile>\BepInEx\LogOutput.log`
- **AutoHotkey v2**: `C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe`

## Helper Scripts
- [launch_and_capture.ps1](./scripts/launch_and_capture.ps1) — Main orchestrator (optional build, launch via Doorstop, wait for log marker, run AHK actions or single shot, close game, print filtered log).
- [ahk_drive.ahk](./scripts/ahk_drive.ahk) — Resolution-independent AutoHotkey v2 action runner (`0.0–1.0` normalized client coordinates).
- [capture_window.ps1](./scripts/capture_window.ps1) — DPI-aware PNG capture of the game window's client area.

## Usage

### 1. Quick boot & screenshot smoke test
Launches in **1280×720 windowed mode on primary monitor `DISPLAY1`** by default (pass `-Fullscreen` to opt into fullscreen, or `-Width` / `-Height` to customize). Uses the `BGPTWEAKS_TEST_WINDOW` env var temporarily during the test run so your normal game display settings are never modified.
```powershell
& ".\.agents\skills\lc-test-harness\scripts\launch_and_capture.ps1" -Build
```
Outputs `BOOT_TO_MARKER_MS: <ms>`, saves `test-captures\latest\01_screen.png` (gitignored), and prints filtered `LogOutput.log` lines.

### 2. Multi-step UI test with AutoHotkey actions
Pass `-Actions` as an ordered string array. Supported actions:
- `sleep:<ms>` — wait `<ms>` milliseconds
- `click:<rx>,<ry>` — left-click normalized client coordinates `(0.0..1.0, 0.0..1.0)`
- `move:<rx>,<ry>` — move cursor without clicking (hover tests)
- `key:<ahkSend>` — send keys via AHK `Send()` (e.g., `key:{F7}`, `key:{Escape}`, `key:{Enter}`, `key:e`)
- `type:<text>` — type literal text via AHK `SendText()`
- `shot:<pngPath>` — capture the game client area synchronously to `<pngPath>`

Example:
```powershell
$out = "test-captures\smoke"
& ".\.agents\skills\lc-test-harness\scripts\launch_and_capture.ps1" -OutDir $out -Actions @(
    "shot:$out\01_main_menu.png",
    "click:0.08,0.59",
    "sleep:900",
    "shot:$out\02_host_screen.png"
)
```

> **Notes**:
> - In the `Dev` profile, **UnityExplorer**'s toolbar starts visible at the top of the screen; press `key:{F7}` once if you want to hide it before screenshots.
> - AutoHotkey v2 is invoked with `/ErrorStdOut`, so script errors print inline instead of blocking on a popup dialog.

## Verification Checklist
1. Inspect every captured PNG with `read_file` to check layout, overlap, alignment, and text readability.
2. Check the `---FILTERED_LOG---` section printed at the end for:
   - Expected `[Info : BGPTweaks]` lines (`loaded`, `Main menu loaded`, `[FastBoot]`, `[TestingSlot]`, `[SettingsSync]`).
   - Zero unexpected `Error`, `Exception`, or `NullReferenceException` entries.
3. Confirm `BOOT_TO_MARKER_MS` stays fast when intro-skip changes are made.

## Safety Notes
- AutoHotkey sends real mouse and keyboard input to the foreground window. Avoid running `-Actions` tests while the user is actively typing/clicking elsewhere unless requested.
- Unless `-KeepOpen` is explicitly passed, the orchestrator always closes `Lethal Company` in `finally`.

## Verified Normalized Menu Coordinates (`1280x720` windowed, `DISPLAY1`)
| Screen | Element | Normalized `(rx, ry)` |
| --- | --- | --- |
| Main Menu | `> Host` | `0.08,0.59` |
| Host Screen | `[ Confirm ]` | `0.495,0.59` |
| Host Screen | `[ Back ]` | `0.495,0.645` |
| Host Screen | `Testing Only` slot | `0.77,0.74` |
