Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
Name "舟策 ArkRelay"
OutFile "${SETUP}"
Icon "${APPICON}"
UninstallIcon "${APPICON}"
RequestExecutionLevel user
InstallDir "D:\ArkRelay"
InstallDirRegKey HKCU "Software\ArkRelay" "Path"
SetCompressor /SOLID lzma
SetCompressorDictSize 16
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "0.1.0.0"
VIAddVersionKey "ProductName" "舟策 ArkRelay"
VIAddVersionKey "CompanyName" "ArkRelay contributors"
VIAddVersionKey "FileDescription" "舟策 Windows 安装程序"
VIAddVersionKey "LegalCopyright" "ArkRelay contributors"
VIAddVersionKey "FileVersion" "${VERSION}"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArkRelay"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\ArkRelay.exe"
!define MUI_FINISHPAGE_RUN_TEXT "启动舟策"
!define MUI_ICON "${APPICON}"
!define MUI_UNICON "${APPICON}"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除舟策程序和快捷方式。UserData 内的账号档案、日志和识别引擎将保留在原位置。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

!macro CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\ArkRelay-Desktop") p.r0'
  ${If} $0 P<> 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONSTOP "请先退出舟策后重试。" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "请在 64 位 Windows 上运行。" /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
  !insertmacro CheckRunning
  ${If} $INSTDIR == "D:\ArkRelay"
  ${AndIfNot} ${FileExists} "D:\*.*"
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\ArkRelay"
  ${EndIf}
FunctionEnd

Function un.onInit
  !insertmacro CheckRunning
FunctionEnd

Section "舟策"
  SetShellVarContext current
  ${If} ${FileExists} "$INSTDIR\*.*"
  ${AndIfNot} ${FileExists} "$INSTDIR\ArkRelay.exe"
  ${AndIfNot} ${FileExists} "$INSTDIR\UserData\*.*"
    MessageBox MB_OK|MB_ICONSTOP "请选择空文件夹或已有的舟策目录。" /SD IDOK
    SetErrorLevel 4
    Abort
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r "${PAYLOAD}\*"
  IfErrors 0 +3
    SetErrorLevel 5
    Abort
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/PORTABLE" $1
  ${If} ${Errors}
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    WriteRegStr HKCU "Software\ArkRelay" "Path" "$INSTDIR"
    WriteRegStr HKCU "${UNKEY}" "DisplayName" "舟策 ArkRelay"
    WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${UNKEY}" "Publisher" "ArkRelay contributors"
    WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\ArkRelay.exe"
    WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
    CreateShortCut "$SMPROGRAMS\舟策 ArkRelay.lnk" "$INSTDIR\ArkRelay.exe"
  ${EndIf}
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "Software\ArkRelay" "Path"
  ${If} $0 == $INSTDIR
    Delete "$SMPROGRAMS\舟策 ArkRelay.lnk"
    DeleteRegKey HKCU "${UNKEY}"
    DeleteRegValue HKCU "Software\ArkRelay" "Path"
    DeleteRegKey /ifempty HKCU "Software\ArkRelay"
  ${EndIf}
  !include "${UNFILES}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
