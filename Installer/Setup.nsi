Unicode true
SetCompressor /SOLID lzma
!define ProductName "司凤音乐盒"
Name "${ProductName}"
VIProductVersion "1.0.1.0"
VIAddVersionKey /LANG=2052 "ProductName" "${ProductName}"
VIAddVersionKey /LANG=2052 "FileDescription" "${ProductName}安装程序"
VIAddVersionKey /LANG=2052 "FileVersion" "1.0.1.0"
VIAddVersionKey /LANG=2052 "LegalCopyright" ""
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\LOL Voice"
InstallDirRegKey HKCU "Software\LOL Voice" "InstallDirectory"
RequestExecutionLevel user
ShowInstDetails show
AutoCloseWindow true

!include "LogicLib.nsh"
!include "x64.nsh"
!define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\LOLVoice"

Page instfiles
UninstPage instfiles
LoadLanguageFile "${NSISDIR}\Contrib\Language files\SimpChinese.nlf"

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_ICONSTOP "${ProductName}安装程序需要 64 位 Windows。"
        Abort
    ${EndIf}
    SetRegView 64
    SetShellVarContext current
FunctionEnd

Section "${ProductName}"
    InitPluginsDir
    SetOutPath "$PLUGINSDIR"
    File "Prepare.ps1"
    File "Install-Cable.ps1"
    DetailPrint "检查 .NET 10 运行时和局域网访问设置..."
    ${DisableX64FSRedirection}
    ClearErrors
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\Prepare.ps1" -AppPath "$INSTDIR\LOL-Voice.exe"' $0
    ${EnableX64FSRedirection}
    ${If} ${Errors}
        StrCpy $0 1
    ${EndIf}
    ${If} $0 != 0
    ${AndIf} $0 != 20
        MessageBox MB_ICONSTOP "无法配置 .NET 或局域网访问。请确认网络可用，并允许 Windows 的管理员确认。" /SD IDOK
        SetErrorLevel 1
        Abort
    ${EndIf}
    ${If} $0 == 20
        SetRebootFlag true
    ${EndIf}

    SetOutPath "$INSTDIR"
    File /oname=LOL-Voice.exe "${PAYLOAD}"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\${ProductName}.lnk" "$INSTDIR\LOL-Voice.exe"
    Delete "$SMPROGRAMS\LOL Voice.lnk"
    WriteRegStr HKCU "Software\LOL Voice" "InstallDirectory" "$INSTDIR"
    WriteRegStr HKCU "${UninstallKey}" "DisplayName" "${ProductName}"
    WriteRegStr HKCU "${UninstallKey}" "DisplayIcon" "$INSTDIR\LOL-Voice.exe"
    WriteRegStr HKCU "${UninstallKey}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UninstallKey}" "InstallLocation" "$INSTDIR"
    WriteRegDWORD HKCU "${UninstallKey}" "NoModify" 1
    WriteRegDWORD HKCU "${UninstallKey}" "NoRepair" 1

    IfSilent installed
    DetailPrint "检查 VB-Audio VB-CABLE 虚拟音频驱动..."
    ${DisableX64FSRedirection}
    ClearErrors
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$PLUGINSDIR\Install-Cable.ps1"' $0
    ${EnableX64FSRedirection}
    IfErrors cableError
    ${If} $0 == 0
        Goto launchApp
    ${EndIf}
    ${If} $0 != 10
        Goto cableError
    ${EndIf}

    MessageBox MB_ICONQUESTION|MB_YESNO "需要 VB-Audio 的 VB-CABLE 虚拟音频驱动。现在从官网下载并打开原版安装器吗？原版窗口打开后，请点击 Install Driver。VB-CABLE 是捐赠软件，欢迎在 vb-audio.com 支持作者。" /SD IDNO IDNO launchApp
    DetailPrint "正在从 VB-Audio 下载并验证原版安装器..."
    ${DisableX64FSRedirection}
    ClearErrors
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$PLUGINSDIR\Install-Cable.ps1" -Install' $0
    ${EnableX64FSRedirection}
    IfErrors cableError
    ${If} $0 == 20
        SetRebootFlag true
        MessageBox MB_ICONINFORMATION "请重启 Windows，以完成 VB-CABLE 安装。重启后可从开始菜单打开${ProductName}，在 LOL 里选择 CABLE Output 作为麦克风。" /SD IDOK
        Goto installed
    ${EndIf}
    ${If} $0 == 10
        MessageBox MB_ICONINFORMATION "${ProductName}已安装。系统尚未检测到 VB-CABLE。如果已在原版安装器中完成安装，请先重启 Windows。" /SD IDOK
        Goto launchApp
    ${EndIf}
    ${If} $0 == 0
        Goto launchApp
    ${EndIf}

cableError:
    MessageBox MB_ICONINFORMATION|MB_YESNO "${ProductName}已安装，但未能检查或启动 VB-CABLE 安装器。现在打开 VB-Audio 官网手动安装吗？" /SD IDNO IDNO launchApp
    ExecShell "open" "https://vb-audio.com/Cable/"
launchApp:
    IfRebootFlag installed
    Exec '"$INSTDIR\LOL-Voice.exe"'
installed:
SectionEnd

Function un.onInit
    SetRegView 64
    SetShellVarContext current
FunctionEnd

Section "Uninstall"
    InitPluginsDir
    SetOutPath "$PLUGINSDIR"
    File "Prepare.ps1"
    ${DisableX64FSRedirection}
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\Prepare.ps1" -AppPath "$INSTDIR\LOL-Voice.exe" -RemoveFirewall' $0
    ${EnableX64FSRedirection}
    ${If} $0 != 0
        DetailPrint "未能移除该安装目录的防火墙规则。"
    ${EndIf}
    Delete "$SMPROGRAMS\${ProductName}.lnk"
    Delete "$INSTDIR\LOL-Voice.exe"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    DeleteRegKey HKCU "${UninstallKey}"
    DeleteRegValue HKCU "Software\LOL Voice" "InstallDirectory"
    DeleteRegKey /ifempty HKCU "Software\LOL Voice"
SectionEnd
