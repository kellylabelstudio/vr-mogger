Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "nsDialogs.nsh"
!include "WinMessages.nsh"
Var PreviousVersion
Var WaitLabel
Var Waiting
Var IsUpdate
Var AppGuard
Var SetupGuard
!define ROOT "${__FILEDIR__}\.."
!define VERSION "1.7.0-beta.4"
Name "VR Mogger ${VERSION}"
OutFile "${ROOT}\dist\VRMogger-${VERSION}-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\VRMogger"
InstallDirRegKey HKCU "Software\VRMogger" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "1.7.0.4"
VIAddVersionKey /LANG=1033 "ProductName" "VR Mogger"
VIAddVersionKey /LANG=1033 "CompanyName" "Kelly Label Studio x MK2XX2"
VIAddVersionKey /LANG=1033 "FileDescription" "VR Mogger beta setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) 2026 Kelly Label Studio x MK2XX2"
!define MUI_ABORTWARNING
!define MUI_ICON "${ROOT}\bin\App.ico"
!define MUI_UNICON "${ROOT}\bin\App.ico"
Page custom UpgradePage UpgradeLeave
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipOnUpgrade
!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipOnUpgrade
!insertmacro MUI_PAGE_LICENSE "${ROOT}\LICENSE"
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipOnUpgrade
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\VRMogger.exe"
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipOnUpgrade
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro CheckAppClosed
check_app:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "VRMogger_SingleInstance") p.r0'
  StrCmp $0 0 app_closed
  System::Call 'kernel32::CloseHandle(p r0)'
  IfSilent 0 +3
    SetErrorLevel 2
    Abort
  MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Please exit VR Mogger from its tray menu first so it can restore your display. Then click Retry." IDRETRY check_app
  Abort
app_closed:
!macroend

Function SkipOnUpgrade
  StrCmp $IsUpdate 1 0 done
  Abort
done:
FunctionEnd

; Input $1: 0 only checks, 1 requests exit. Output $0: 0 closed, 1 closing/ready,
; 2 active game or restore, 3 open dashboard/recovery, 4 legacy or unavailable.
Function AskRunningApp
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "VRMogger_SingleInstance") p.r0'
  StrCmp $0 0 done
  System::Call 'kernel32::CloseHandle(p r0)'
  System::Call 'user32::FindWindowW(p 0, w "VRMogger.UpdateEndpoint.1") p.r2'
  StrCmp $2 0 legacy
  System::Call 'user32::SendMessageTimeoutW(p r2, i 0x8053, p r1, p 0, i 2, i 700, *p .r0) p.r2'
  StrCmp $2 0 legacy
  StrCmp $0 1 done
  StrCmp $0 2 done
  StrCmp $0 3 done
legacy:
  StrCpy $0 4
done:
FunctionEnd

Function UpgradePage
  StrCmp $IsUpdate 1 +2
  Abort
  !insertmacro MUI_HEADER_TEXT "Update VR Mogger" "$PreviousVersion to ${VERSION}"
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 5u 100% 35u "Update your installed copy and reopen VR Mogger. Your profiles, startup preference, and recovery record stay in place."
  Pop $0
  ${NSD_CreateLabel} 0 49u 100% 50u ""
  Pop $WaitLabel
  GetDlgItem $2 $HWNDPARENT 1
  ${NSD_SetText} $2 "Update"
  StrCpy $1 0
  Call AskRunningApp
  ${If} $0 == 2
    ${NSD_SetText} $WaitLabel "A display session is active. Setup can wait here until the desktop is restored."
    ${NSD_SetText} $2 "Update when idle"
  ${ElseIf} $0 == 4
    ${NSD_SetText} $WaitLabel "This copy needs a manual exit. Choose Exit in its tray menu. Setup will continue once it closes."
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function UpgradeLeave
  StrCpy $1 1
  Call AskRunningApp
  ${If} $0 == 0
    Return
  ${EndIf}
  Call ShowWaitReason
  StrCmp $Waiting 1 alreadyWaiting
  StrCpy $Waiting 1
  GetDlgItem $2 $HWNDPARENT 1
  EnableWindow $2 0
  ${NSD_CreateTimer} CheckUpgradeReady 1000
alreadyWaiting:
  Abort
FunctionEnd

Function ShowWaitReason
  ${If} $0 == 1
    ${NSD_SetText} $WaitLabel "Closing VR Mogger…"
  ${ElseIf} $0 == 2
    ${NSD_SetText} $WaitLabel "Waiting for the desktop to be restored. For a manual session, choose Restore desktop in the tray. You can cancel setup."
  ${ElseIf} $0 == 3
    ${NSD_SetText} $WaitLabel "Close Settings after saving any edits, or finish recovery in the tray. Setup will continue automatically."
  ${Else}
    ${NSD_SetText} $WaitLabel "Choose Exit from the older copy's tray menu. Setup will continue automatically."
  ${EndIf}
FunctionEnd

Function CheckUpgradeReady
  StrCpy $1 1
  Call AskRunningApp
  ${If} $0 == 0
    ${NSD_KillTimer} CheckUpgradeReady
    StrCpy $Waiting 0
    GetDlgItem $2 $HWNDPARENT 1
    EnableWindow $2 1
    System::Call 'user32::PostMessageW(p $HWNDPARENT,i ${WM_COMMAND},p 1,p 0)'
  ${Else}
    Call ShowWaitReason
  ${EndIf}
FunctionEnd

Function GuardReplacement
  ; A silent deployment may close an idle compatible version, but never interrupt
  ; a session, lose an open draft, or display a hidden consent prompt.
  StrCpy $3 0
  IfSilent 0 acquire
  StrCpy $1 1
  Call AskRunningApp
  StrCmp $0 0 acquire
  StrCmp $0 1 0 busy
  ; The app accepted the request. Its window can disappear before its mutex.
  ; Wait for exclusive ownership without sending another shutdown request.
  StrCpy $3 20
acquire:
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "VRMogger_SingleInstance") p.r0 ?e'
  Pop $1
  StrCmp $0 0 busy
  StrCmp $1 183 waitForExit
  StrCpy $AppGuard $0
  Return
waitForExit:
  System::Call 'kernel32::CloseHandle(p r0)'
  IntCmp $3 0 busy busy 0
  Sleep 250
  IntOp $3 $3 - 1
  Goto acquire
busy:
  SetErrorLevel 2
  Abort "VR Mogger is running. The installed executable was left in place."
FunctionEnd

!macro GuardSetup
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "VRMogger_Setup") p.r0 ?e'
  Pop $1
  StrCpy $SetupGuard $0
  StrCmp $SetupGuard 0 setupBusy
  StrCmp $1 183 setupBusy setupReady
setupBusy:
  SetErrorLevel 2
  Abort "Another VR Mogger setup is running."
setupReady:
!macroend

Function .onInit
  !insertmacro GuardSetup
  ${If} ${RunningX64}
    SetRegView 64
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  IntCmp $0 528040 runtime_ok runtime_missing runtime_ok
runtime_missing:
  MessageBox MB_OK|MB_ICONSTOP "VR Mogger requires .NET Framework 4.8 or newer, which is included with Windows 11. On an older Windows installation, get it from https://dotnet.microsoft.com/download/dotnet-framework/net48 before continuing."
  Abort
runtime_ok:
  SetRegView 32
  ReadRegStr $0 HKCU "Software\VRMogger" "InstallDir"
  StrCmp $0 "" fresh
  IfFileExists "$0\VRMogger.exe" 0 fresh
  StrCpy $INSTDIR $0
  StrCpy $IsUpdate 1
  ReadRegStr $PreviousVersion HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "DisplayVersion"
  Return
fresh:
  !insertmacro CheckAppClosed
FunctionEnd

Section "VR Mogger"
  Call GuardReplacement
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  File /oname=VRMogger.pending "${ROOT}\bin\VRMogger.exe"
  File "${ROOT}\LICENSE"
  File "${ROOT}\assets\DM-Sans-OFL.txt"
  File "${ROOT}\README.md"
  File "${ROOT}\START-HERE.txt"
  File "${ROOT}\CHANGELOG.md"
  SetOutPath "$INSTDIR\tools"
  File "${ROOT}\tools\Measure-VRMogger.ps1"
  SetOutPath "$INSTDIR"
  ; Commit on the same volume only after the new executable was fully extracted.
  ; Windows may still hold the old image briefly after its process releases the mutex.
  StrCpy $2 25
commitExe:
  System::Call 'kernel32::MoveFileExW(w "$INSTDIR\VRMogger.pending", w "$INSTDIR\VRMogger.exe", i 9) i.r0 ?e'
  Pop $1
  StrCmp $0 0 0 committed
  ${If} $1 == 5
  ${OrIf} $1 == 32
  ${OrIf} $1 == 33
    IntOp $2 $2 - 1
    ${If} $2 > 0
      Sleep 160
      Goto commitExe
    ${EndIf}
  ${EndIf}
  Delete "$INSTDIR\VRMogger.pending"
  SetErrorLevel 2
  Abort "Could not replace VR Mogger. The old executable is still installed."
committed:
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\VR Mogger"
  CreateShortCut "$SMPROGRAMS\VR Mogger\VR Mogger.lnk" "$INSTDIR\VRMogger.exe"
  CreateShortCut "$SMPROGRAMS\VR Mogger\Uninstall.lnk" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\VRMogger" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "DisplayName" "VR Mogger beta"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "Publisher" "Kelly Label Studio x MK2XX2"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "DisplayIcon" "$INSTDIR\VRMogger.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger" "NoRepair" 1
  System::Call 'kernel32::CloseHandle(p $AppGuard)'
  StrCpy $AppGuard 0
  ${If} $IsUpdate == 1
    SetAutoClose true
  ${EndIf}
SectionEnd

Function .onInstSuccess
  IfSilent done
  StrCmp $IsUpdate 1 0 done
  Exec '"$INSTDIR\VRMogger.exe"'
done:
FunctionEnd

Function un.onInit
  !insertmacro GuardSetup
  !insertmacro CheckAppClosed
FunctionEnd

Section "Uninstall"
  SetShellVarContext current
  ${If} ${RunningX64}
    SetRegView 64
  ${EndIf}
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "VRMogger"
  StrCmp $0 '"$INSTDIR\VRMogger.exe" --minimized' remove_startup
  StrCmp $0 '"$INSTDIR\VRMogger.exe" /minimized' remove_startup keep_startup
remove_startup:
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "VRMogger"
keep_startup:
  SetRegView 32
  Delete "$INSTDIR\VRMogger.exe"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\DM-Sans-OFL.txt"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\START-HERE.txt"
  Delete "$INSTDIR\CHANGELOG.md"
  Delete "$INSTDIR\tools\Measure-VRMogger.ps1"
  RMDir "$INSTDIR\tools"
  Delete "$INSTDIR\Uninstall.exe"
  Delete "$SMPROGRAMS\VR Mogger\VR Mogger.lnk"
  Delete "$SMPROGRAMS\VR Mogger\Uninstall.lnk"
  RMDir "$SMPROGRAMS\VR Mogger"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger"
  DeleteRegKey HKCU "Software\VRMogger"
  ; Keep settings and recovery records in AppData. Never remove an unfinished restoration record.
SectionEnd
