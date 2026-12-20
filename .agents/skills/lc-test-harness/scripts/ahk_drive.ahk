#Requires AutoHotkey v2.0
#SingleInstance Force

winTitle := "ahk_exe Lethal Company.exe"
if !WinWait(winTitle, , 15) {
    FileAppend("ERROR: Timed out waiting for Lethal Company window.`n", "*")
    ExitApp(1)
}

WinActivate(winTitle)
WinWaitActive(winTitle, , 5)
Sleep(150)

CoordMode("Mouse", "Screen")
captureScript := A_ScriptDir "\capture_window.ps1"

for _, action in A_Args {
    colonPos := InStr(action, ":")
    if (colonPos = 0) {
        FileAppend("WARN: Ignoring malformed action: " action "`n", "*")
        continue
    }

    cmd := StrLower(SubStr(action, 1, colonPos - 1))
    val := SubStr(action, colonPos + 1)

    if (cmd = "sleep") {
        Sleep(Integer(val))
    }
    else if (cmd = "click" || cmd = "move") {
        parts := StrSplit(val, ",")
        if (parts.Length != 2) {
            FileAppend("WARN: Invalid coordinates for " cmd ": " val "`n", "*")
            continue
        }
        rx := Number(parts[1])
        ry := Number(parts[2])
        WinActivate(winTitle)
        WinWaitActive(winTitle, , 2)
        WinGetClientPos(&cx, &cy, &cw, &ch, winTitle)
        tx := cx + Round(cw * rx)
        ty := cy + Round(ch * ry)
        MouseMove(tx, ty, 0)
        Sleep(80)
        if (cmd = "click") {
            Click("Left")
            Sleep(60)
        }
    }
    else if (cmd = "key") {
        WinActivate(winTitle)
        WinWaitActive(winTitle, , 2)
        Send(val)
        Sleep(60)
    }
    else if (cmd = "type") {
        WinActivate(winTitle)
        WinWaitActive(winTitle, , 2)
        SendText(val)
        Sleep(60)
    }
    else if (cmd = "shot") {
        errLog := A_Temp "\lc_capture_err.txt"
        try FileDelete(errLog)
        psCmd := A_ComSpec ' /c powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' captureScript '" -OutPath "' val '" 2>"' errLog '"'
        exitCode := RunWait(psCmd, , "Hide")
        if (exitCode != 0) {
            errText := FileExist(errLog) ? FileRead(errLog) : "(no stderr)"
            FileAppend("ERROR: capture_window.ps1 failed (exit " exitCode ") for " val ": " errText "`n", "*")
            ExitApp(exitCode)
        }
    }
    else {
        FileAppend("WARN: Unknown action command: " cmd "`n", "*")
    }
}

ExitApp(0)
