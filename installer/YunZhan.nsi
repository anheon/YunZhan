Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor zlib
CRCCheck on
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "WordFunc.nsh"

!define PRODUCT "云栈 VPS 助手"
!define VERSION "2.0.0"
!define TARGET "$LOCALAPPDATA\Programs\YunZhan"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\YunZhan"
!define LINK "$SMPROGRAMS\${PRODUCT}.lnk"
!define MUI_ICON "..\src\YunZhan.ico"
!define MUI_UNICON "..\src\YunZhan.ico"
Name "${PRODUCT}"
OutFile "..\dist\YunZhan-v${VERSION}-Setup-x64.exe"
InstallDir "${TARGET}"
BrandingText "YunZhan  ${VERSION}   /   Windows x64"
VIProductVersion "2.0.0.0"
VIAddVersionKey /LANG=2052 "ProductName" "${PRODUCT}"
VIAddVersionKey /LANG=2052 "FileDescription" "${PRODUCT} 安装程序"
VIAddVersionKey /LANG=2052 "CompanyName" "YunZhan contributors"
VIAddVersionKey /LANG=2052 "LegalCopyright" "Copyright (c) 2026 YunZhan contributors"
VIAddVersionKey /LANG=2052 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=2052 "ProductVersion" "${VERSION}"

!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "欢迎安装云栈 VPS 助手"
!define MUI_WELCOMEPAGE_TEXT "版本 ${VERSION}  ·  Windows x64$\r$\n$\r$\n程序将安装到当前用户目录，并在开始菜单创建快捷方式。$\r$\n$\r$\n$INSTDIR$\r$\n$\r$\n安装前请退出云栈。安装和卸载桌面程序都不会修改服务器或系统代理。"
!insertmacro MUI_PAGE_WELCOME
!define MUI_LICENSEPAGE_BUTTON "下一步(&N) >"
!define MUI_LICENSEPAGE_TEXT_BOTTOM "云栈采用 AGPL-3.0-only。程序目录中的 SOURCE.zip 包含本版完整源码。点击「下一步」继续安装。"
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\YunZhan.exe"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!define MUI_FINISHPAGE_RUN_TEXT "启动云栈 VPS 助手"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除桌面程序和开始菜单快捷方式。保留本地档案、SSH 密钥、备份和服务器上的节点。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "SimpChinese"

!macro Refuse message
  MessageBox MB_ICONSTOP|MB_OK "${message}" /SD IDOK
  SetErrorLevel 2
  Abort
!macroend

!macro RequireClosed
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\YunZhanDesktopA92") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    !insertmacro Refuse "请先退出正在运行的云栈，再重试。"
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    !insertmacro Refuse "需要 Windows 10 或更高版本的 64 位系统。"
  ${EndIf}
  SetShellVarContext current
  SetRegView 64
  StrCpy $INSTDIR "${TARGET}"
  ReadRegDWORD $1 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $1 < 528040
    !insertmacro Refuse "请先安装 Microsoft .NET Framework 4.8 或更高版本。"
  ${EndIf}
  ReadRegStr $1 HKCU "${ARP}" "InstallLocation"
  ${If} $1 == ""
    ${If} ${FileExists} "$INSTDIR\*.*"
    ${OrIf} ${FileExists} "${LINK}"
      !insertmacro Refuse "目标目录或开始菜单已有同名项目，请先核实，未覆盖现有文件。"
    ${EndIf}
  ${Else}
    ${If} $1 != $INSTDIR
      !insertmacro Refuse "检测到其他安装位置，请先核实原有安装。"
    ${EndIf}
    ReadRegStr $2 HKCU "${ARP}" "DisplayVersion"
    ${VersionCompare} "$2" "${VERSION}" $3
    ${If} $3 == 1
      !insertmacro Refuse "已安装更高版本的云栈。"
    ${EndIf}
  ${EndIf}
  !insertmacro RequireClosed
FunctionEnd

Section "云栈" Main
  !insertmacro RequireClosed
  SetOutPath "$INSTDIR"
  SetOverwrite on
  File "..\build\YunZhan.exe"
  File "..\LICENSE"
  File "..\NOTICE.txt"
  File "..\build\SOURCE.zip"
  File "/oname=GUIDE.md" "..\docs\guide.md"
  File "..\SECURITY.md"
  File "..\THIRD_PARTY.md"
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "${LINK}" "$INSTDIR\YunZhan.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "${PRODUCT}"
  WriteRegStr HKCU "${ARP}" "Publisher" "YunZhan contributors"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\YunZhan.exe,0"
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKCU "${ARP}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
  WriteRegStr HKCU "${ARP}" "URLInfoAbout" "https://github.com/anheon/YunZhan"
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
  ${If} ${Errors}
    !insertmacro Refuse "安装未能完成，请检查当前用户目录的写入权限。"
  ${EndIf}
SectionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  ReadRegStr $1 HKCU "${ARP}" "InstallLocation"
  ${If} $INSTDIR != "${TARGET}"
  ${OrIf} $1 != $INSTDIR
    !insertmacro Refuse "找不到对应的安装记录，已停止卸载。"
  ${EndIf}
  !insertmacro RequireClosed
FunctionEnd

Section "Uninstall"
  !insertmacro RequireClosed
  Delete "$INSTDIR\YunZhan.exe"
  ${If} ${FileExists} "$INSTDIR\YunZhan.exe"
    !insertmacro Refuse "程序仍被占用，请关闭后重试。"
  ${EndIf}
  Delete "${LINK}"
  Delete "$INSTDIR\GUIDE.md"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\NOTICE.txt"
  Delete "$INSTDIR\SOURCE.zip"
  Delete "$INSTDIR\SECURITY.md"
  Delete "$INSTDIR\THIRD_PARTY.md"
  Delete "$INSTDIR\Uninstall.exe"
  DeleteRegKey HKCU "${ARP}"
  RMDir "$INSTDIR"
SectionEnd
