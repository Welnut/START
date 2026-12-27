Unicode True
SetCompressor /SOLID lzma

!define APP_NAME "START"
!define APP_VERSION "1.0.0"
!define APP_PUBLISHER "Welnut"
!define APP_URL "https://github.com/Welnut/START"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\START"

Name "${APP_NAME} ${APP_VERSION}"
OutFile "..\build\START-Setup-x64.exe"
InstallDir "$LOCALAPPDATA\Programs\START"
InstallDirRegKey HKCU "${UNINST_KEY}" "InstallLocation"
RequestExecutionLevel user
ShowInstDetails show
ShowUnInstDetails show

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "Sections.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"

!define MUI_ICON "..\outputs\Lumen\source\Lumen.ico"
!define MUI_UNICON "..\outputs\Lumen\source\Lumen.ico"
!define MUI_ABORTWARNING

!define MUI_FINISHPAGE_RUN "$INSTDIR\START.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--background"
!define MUI_FINISHPAGE_RUN_TEXT "立即启动 START"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "SimpChinese"

VIProductVersion "1.0.0.0"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "ProductName" "START"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "FileDescription" "START Windows 11 开始菜单安装程序"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "FileVersion" "${APP_VERSION}.0"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=${LANG_SIMPCHINESE} "LegalCopyright" "GPL-3.0"

Var Ps64
Var DetectedWindhawk
Var CliSkipWindhawk
Var CliNoAutoStart
Var CliNoStartMenu
Var CliNoRun
Var CliNoLaunchWh
Var CliIsolatedTest
Var CliWhOverride
Var CliWhOffline
Var CliWhPortableTarget

Section "START 主程序" SecCore
  SectionIn RO
  SetOutPath "$INSTDIR"

  ; Stop ONLY a running START.exe whose path matches $INSTDIR\START.exe (safe during isolated tests)
  ${If} $CliIsolatedTest != "1"
    nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -Command "$$target = [IO.Path]::GetFullPath(\"$INSTDIR\START.exe\"); $$hit = Get-Process -Name START -ErrorAction SilentlyContinue | Where-Object { try { [string]::Equals($$_.Path, $$target, [StringComparison]::OrdinalIgnoreCase) } catch { $$false } }; if ($$hit) { Start-Process -FilePath $$target -ArgumentList \"--exit\" -Wait; Start-Sleep -Milliseconds 300 }"'
  ${EndIf}

  File "..\build\START.exe"
  File "..\LICENSE"
  File "..\README.md"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ${If} $CliIsolatedTest != "1"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_NAME}"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${APP_VERSION}"
    WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
    WriteRegStr HKCU "${UNINST_KEY}" "URLInfoAbout" "${APP_URL}"
    WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\START.exe,0"
    WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
    ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
    IntFmt $0 "0x%08X" $0
    WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" "$0"
  ${EndIf}
SectionEnd

SectionGroup /e "Windhawk 液态玻璃联动（推荐）" SecGroupWindhawk
  Section "安装或复用 Windhawk" SecWindhawk
    ; Configuration runs in -ConfigureWindhawk after sub-section flags are known
  SectionEnd

  Section "任务栏动态透明与液态玻璃模块" SecModTaskbar
    ; Handled by -ConfigureWindhawk
  SectionEnd

  Section "通知中心、日历与搜索框液态玻璃模块" SecModNotif
    ; Handled by -ConfigureWindhawk
  SectionEnd
SectionGroupEnd

Section "-ConfigureWindhawk" SecConfigureWindhawk
  ${If} ${SectionIsSelected} ${SecWindhawk}
    InitPluginsDir
    SetOutPath "$PLUGINSDIR\whsetup"
    File "setup-windhawk.ps1"
    SetOutPath "$PLUGINSDIR\whsetup\mods"
    File "mods\windows-11-taskbar-styler.wh.cpp"
    File "mods\windows-11-notification-center-styler.wh.cpp"

    StrCpy $R0 '-NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\whsetup\setup-windhawk.ps1" -AppDir "$INSTDIR" -WindhawkAction Auto -ModsSourceInputDir "$PLUGINSDIR\whsetup\mods"'
    ${If} ${SectionIsSelected} ${SecModTaskbar}
      StrCpy $R0 '$R0 -EnableTaskbarMod'
    ${EndIf}
    ${If} ${SectionIsSelected} ${SecModNotif}
      StrCpy $R0 '$R0 -EnableNotificationMod'
    ${EndIf}
    ${If} $CliWhOverride != ""
      StrCpy $R0 '$R0 -ExistingWindhawkOverride "$CliWhOverride"'
    ${EndIf}
    ${If} $CliWhOffline != ""
      StrCpy $R0 '$R0 -OfflineInstallerPath "$CliWhOffline"'
    ${EndIf}
    ${If} $CliWhPortableTarget != ""
      StrCpy $R0 '$R0 -InstallPortableTarget "$CliWhPortableTarget"'
    ${EndIf}
    ${If} $CliNoLaunchWh == "1"
      StrCpy $R0 '$R0 -NoLaunchWindhawk'
    ${EndIf}

    DetailPrint "正在配置 Windhawk 联动..."
    nsExec::ExecToLog '"$Ps64" $R0'
    Pop $0
    ${If} $0 != 0
      DetailPrint "Windhawk 配置返回错误码 $0"
      ${IfNot} ${Silent}
        MessageBox MB_OK|MB_ICONEXCLAMATION "Windhawk 配置未能自动完成（错误码 $0）。START 开始菜单本身仍可正常使用，稍后可重新运行安装程序重试。"
      ${EndIf}
    ${EndIf}
  ${EndIf}
SectionEnd

Section "开机自动启动" SecAutoStart
  ${If} $CliIsolatedTest != "1"
    DetailPrint "正在配置开机自动启动..."
    nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -Command "$$exe = \"$INSTDIR\START.exe\"; $$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($$exe)); $$t = $$asm.GetType(\"LumenShortcut\"); $$ok = $$t.GetMethod(\"SetAutoStart\").Invoke($$null, @($$true, $$exe)); if (-not $$ok) { exit 1 }"'
  ${EndIf}
SectionEnd

Section "开始菜单快捷方式" SecShortcut
  CreateShortcut "$SMPROGRAMS\START.lnk" "$INSTDIR\START.exe" "" "$INSTDIR\START.exe" 0
SectionEnd

LangString DESC_SecCore ${LANG_SIMPCHINESE} "安装 START 主程序、图标与卸载程序（必装）。默认路径为当前用户目录，个人布局保存在 %LOCALAPPDATA%\START。"
LangString DESC_SecGroupWindhawk ${LANG_SIMPCHINESE} "任务栏、通知中心、日历与搜索框的液态玻璃效果依赖 Windhawk。取消勾选可仅安装 START 开始菜单。"
LangString DESC_SecWindhawk ${LANG_SIMPCHINESE} "如已安装 Windhawk 将直接复用；未安装时自动在线下载官方最新版 Windhawk 并以便携模式安装。"
LangString DESC_SecModTaskbar ${LANG_SIMPCHINESE} "配置 Windows 11 Taskbar Styler（含多屏动态玻璃补丁）。仅在便携版 Windhawk 中自动编译部署。"
LangString DESC_SecModNotif ${LANG_SIMPCHINESE} "配置 Windows 11 Notification Center Styler（通知中心、日历、控制中心与搜索框玻璃）。"
LangString DESC_SecAutoStart ${LANG_SIMPCHINESE} "登录 Windows 后在后台静默启动 START。"
LangString DESC_SecShortcut ${LANG_SIMPCHINESE} "在系统开始菜单程序列表中创建 START 快捷方式。"

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecCore} $(DESC_SecCore)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecGroupWindhawk} $(DESC_SecGroupWindhawk)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecWindhawk} $(DESC_SecWindhawk)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecModTaskbar} $(DESC_SecModTaskbar)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecModNotif} $(DESC_SecModNotif)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecAutoStart} $(DESC_SecAutoStart)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecShortcut} $(DESC_SecShortcut)
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Function DetectExistingWindhawk
  StrCpy $DetectedWindhawk ""
  ${If} ${FileExists} "$INSTDIR\Windhawk\windhawk.exe"
    StrCpy $DetectedWindhawk "$INSTDIR\Windhawk"
    Return
  ${EndIf}
  ${If} ${FileExists} "$LOCALAPPDATA\Windhawk\windhawk.exe"
    StrCpy $DetectedWindhawk "$LOCALAPPDATA\Windhawk"
    Return
  ${EndIf}
  SetRegView 64
  ReadRegStr $0 HKLM "SOFTWARE\Windhawk" "InstallLocation"
  ${If} $0 != ""
  ${AndIf} ${FileExists} "$0\windhawk.exe"
    StrCpy $DetectedWindhawk $0
    Return
  ${EndIf}
  ReadRegStr $0 HKLM "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk" "InstallLocation"
  ${If} $0 != ""
  ${AndIf} ${FileExists} "$0\windhawk.exe"
    StrCpy $DetectedWindhawk $0
    Return
  ${EndIf}
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk" "InstallLocation"
  ${If} $0 != ""
  ${AndIf} ${FileExists} "$0\windhawk.exe"
    StrCpy $DetectedWindhawk $0
    Return
  ${EndIf}
  ${If} ${FileExists} "$PROGRAMFILES64\Windhawk\windhawk.exe"
    StrCpy $DetectedWindhawk "$PROGRAMFILES64\Windhawk"
    Return
  ${EndIf}
  ${If} ${FileExists} "$PROGRAMFILES32\Windhawk\windhawk.exe"
    StrCpy $DetectedWindhawk "$PROGRAMFILES32\Windhawk"
    Return
  ${EndIf}
FunctionEnd

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "START 仅支持 64 位 Windows 11 系统。"
    Abort
  ${EndIf}

  ${If} ${FileExists} "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
    StrCpy $Ps64 "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
  ${Else}
    StrCpy $Ps64 "$WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
  ${EndIf}

  StrCpy $CliSkipWindhawk "0"
  StrCpy $CliNoAutoStart "0"
  StrCpy $CliNoStartMenu "0"
  StrCpy $CliNoRun "0"
  StrCpy $CliNoLaunchWh "0"
  StrCpy $CliIsolatedTest "0"
  StrCpy $CliWhOverride ""
  StrCpy $CliWhOffline ""
  StrCpy $CliWhPortableTarget ""

  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/SKIPWINDHAWK" $R1
  ${IfNot} ${Errors}
    StrCpy $CliSkipWindhawk "1"
    !insertmacro UnselectSection ${SecWindhawk}
    !insertmacro UnselectSection ${SecModTaskbar}
    !insertmacro UnselectSection ${SecModNotif}
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/NOAUTOSTART" $R1
  ${IfNot} ${Errors}
    StrCpy $CliNoAutoStart "1"
    !insertmacro UnselectSection ${SecAutoStart}
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/NOSTARTMENU" $R1
  ${IfNot} ${Errors}
    StrCpy $CliNoStartMenu "1"
    !insertmacro UnselectSection ${SecShortcut}
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/NORUN" $R1
  ${IfNot} ${Errors}
    StrCpy $CliNoRun "1"
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/NOLAUNCHWH" $R1
  ${IfNot} ${Errors}
    StrCpy $CliNoLaunchWh "1"
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/ISOLATEDTEST" $R1
  ${IfNot} ${Errors}
    StrCpy $CliIsolatedTest "1"
  ${EndIf}

  ClearErrors
  ${GetOptions} $R0 "/WHOVERRIDE=" $CliWhOverride
  ClearErrors
  ${GetOptions} $R0 "/WHOFFLINE=" $CliWhOffline
  ClearErrors
  ${GetOptions} $R0 "/WHPORTABLETARGET=" $CliWhPortableTarget

  Call DetectExistingWindhawk
  ${If} $DetectedWindhawk != ""
    SectionSetText ${SecWindhawk} "复用已安装的 Windhawk（$DetectedWindhawk）"
  ${Else}
    SectionSetText ${SecWindhawk} "在线安装官方 Windhawk（便携版）"
  ${EndIf}
FunctionEnd

Function .onSelChange
  ${IfNot} ${SectionIsSelected} ${SecWindhawk}
    !insertmacro UnselectSection ${SecModTaskbar}
    !insertmacro UnselectSection ${SecModNotif}
  ${EndIf}
FunctionEnd

Function .onInstSuccess
  ; If user unchecked Windhawk, explicitly write windhawk-path.txt = disabled
  ${IfNot} ${SectionIsSelected} ${SecWindhawk}
    InitPluginsDir
    SetOutPath "$PLUGINSDIR\whskip"
    File "setup-windhawk.ps1"
    nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\whskip\setup-windhawk.ps1" -AppDir "$INSTDIR" -WindhawkAction Skip'
  ${EndIf}

  ${If} ${Silent}
  ${AndIf} $CliNoRun != "1"
    Exec '"$INSTDIR\START.exe" --background'
  ${EndIf}
FunctionEnd

Function un.onInit
  ${If} ${FileExists} "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
    StrCpy $Ps64 "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
  ${Else}
    StrCpy $Ps64 "$WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
  ${EndIf}
FunctionEnd

Section "Uninstall"
  ; Gracefully exit ONLY if running START.exe matches $INSTDIR\START.exe
  nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -Command "$$target = [IO.Path]::GetFullPath(\"$INSTDIR\START.exe\"); $$hit = Get-Process -Name START -ErrorAction SilentlyContinue | Where-Object { try { [string]::Equals($$_.Path, $$target, [StringComparison]::OrdinalIgnoreCase) } catch { $$false } }; if ($$hit) { Start-Process -FilePath $$target -ArgumentList \"--exit\" -Wait; Start-Sleep -Milliseconds 300 }"'

  ; Remove autostart only if it belongs to $INSTDIR\START.exe
  nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -Command "$$exe = [IO.Path]::GetFullPath(\"$INSTDIR\START.exe\"); if (Test-Path -LiteralPath $$exe) { $$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($$exe)); $$t = $$asm.GetType(\"LumenShortcut\"); $$null = $$t.GetMethod(\"SetAutoStart\").Invoke($$null, @($$false, $$exe)) }"'

  ; Remove Start Menu shortcut only if it points to $INSTDIR\START.exe
  nsExec::ExecToLog '"$Ps64" -NoProfile -ExecutionPolicy Bypass -Command "$$lnk = [IO.Path]::Combine([Environment]::GetFolderPath(\"Programs\"), \"START.lnk\"); if (Test-Path -LiteralPath $$lnk) { $$sh = New-Object -ComObject WScript.Shell; $$sc = $$sh.CreateShortcut($$lnk); if ([string]::Equals($$sc.TargetPath, \"$INSTDIR\START.exe\", [StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $$lnk -Force } }"'

  ; If portable Windhawk was installed inside $INSTDIR by START, stop it cleanly before deleting $INSTDIR\Windhawk
  ${If} ${FileExists} "$INSTDIR\windhawk-installed-by-start.txt"
    ${If} ${FileExists} "$INSTDIR\Windhawk\windhawk.exe"
      nsExec::ExecToLog '"$INSTDIR\Windhawk\windhawk.exe" -exit -wait'
      RMDir /r "$INSTDIR\Windhawk"
    ${EndIf}
  ${EndIf}

  Delete "$INSTDIR\START.exe"
  Delete "$INSTDIR\windhawk-path.txt"
  Delete "$INSTDIR\windhawk-installed-by-start.txt"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  ; Check if this uninstall matches the registered InstallLocation before deleting HKCU Uninstall key
  ReadRegStr $0 HKCU "${UNINST_KEY}" "InstallLocation"
  ${If} $0 == "$INSTDIR"
    DeleteRegKey HKCU "${UNINST_KEY}"
  ${EndIf}

  ; Always preserve %LOCALAPPDATA%\START in silent mode; ask interactively with default No
  ${IfNot} ${Silent}
    ${If} ${FileExists} "$LOCALAPPDATA\START\*.*"
      MessageBox MB_YESNO|MB_DEFBUTTON2|MB_ICONQUESTION "是否同时删除个人布局与配置文件（$LOCALAPPDATA\START）？$\r$\n$\r$\n选择“否”将保留你的磁贴分组、图片设置和外观配置。" IDNO keep_data
      RMDir /r "$LOCALAPPDATA\START"
      keep_data:
    ${EndIf}
  ${EndIf}
SectionEnd
