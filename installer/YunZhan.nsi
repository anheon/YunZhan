Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor zlib
CRCCheck on
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "WordFunc.nsh"
!include "FileFunc.nsh"
!include "nsDialogs.nsh"
!include "Win\COM.nsh"

!define PRODUCT "云栈 VPS 助手"
!define VERSION "2.2.1"
!define TARGET "$LOCALAPPDATA\Programs\YunZhan"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\YunZhan"
!define LINK "$SMPROGRAMS\${PRODUCT}.lnk"
!define DESKTOP_LINK "$DESKTOP\${PRODUCT}.lnk"
Var PreviousDir
Var MenuChoice
Var DesktopChoice
Var MenuBox
Var DesktopBox
Var LinkTarget
Var ValidationError
!define MUI_ICON "..\src\YunZhan.ico"
!define MUI_UNICON "..\src\YunZhan.ico"
Name "${PRODUCT}"
OutFile "..\dist\YunZhan-v${VERSION}-Setup-x64.exe"
InstallDir "${TARGET}"
BrandingText "YunZhan  ${VERSION}   /   Windows x64"
VIProductVersion "2.2.1.0"
VIAddVersionKey /LANG=2052 "ProductName" "${PRODUCT}"
VIAddVersionKey /LANG=2052 "FileDescription" "${PRODUCT} 安装程序"
VIAddVersionKey /LANG=2052 "CompanyName" "YunZhan contributors"
VIAddVersionKey /LANG=2052 "LegalCopyright" "Copyright (c) 2026 YunZhan contributors"
VIAddVersionKey /LANG=2052 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=2052 "ProductVersion" "${VERSION}"

!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "欢迎安装云栈 VPS 助手"
!define MUI_WELCOMEPAGE_TEXT "版本 ${VERSION}  ·  Windows x64$\r$\n$\r$\n首次安装时可以选择安装位置。你可以分别选择是否在桌面和开始菜单创建快捷方式。$\r$\n$\r$\n安装前请退出云栈。安装和卸载桌面程序都不会修改服务器或系统代理。"
!insertmacro MUI_PAGE_WELCOME
!define MUI_LICENSEPAGE_BUTTON "下一步(&N) >"
!define MUI_LICENSEPAGE_TEXT_BOTTOM "云栈采用 AGPL-3.0-only。程序目录中的 SOURCE.zip 包含本版完整源码。点击「下一步」继续安装。"
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!define MUI_DIRECTORYPAGE_TEXT_TOP "请选择当前用户可写的空文件夹，或输入新文件夹的路径。服务器档案和备份仍保存在原位置。"
!define MUI_PAGE_CUSTOMFUNCTION_SHOW ShowDirectory
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE CheckDirectory
!insertmacro MUI_PAGE_DIRECTORY
Page custom ShowShortcuts CheckShortcuts
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\YunZhan.exe"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!define MUI_FINISHPAGE_RUN_TEXT "启动云栈 VPS 助手"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除云栈程序和安装时创建的快捷方式。保留本地档案、SSH 密钥、备份和服务器上的节点。"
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

; A shortcut may have been replaced since installation. Only manage our own links.
!macro ReadLinkTarget prefix
Function ${prefix}ReadLinkTarget
  ; $0 holds the shortcut path. Fail closed on unreadable or invalid files.
  StrCpy $LinkTarget ""
  StrCpy $1 0
  !insertmacro ComHlpr_CreateInProcInstance ${CLSID_ShellLink} ${IID_IShellLink} r1 ""
  ${If} $1 P<> 0
    StrCpy $2 0
    ${IUnknown::QueryInterface} $1 '("${IID_IPersistFile}",.r2)'
    ${If} $2 P<> 0
      ${IPersistFile::Load} $2 '("$0",0).r3'
      ${If} $3 = 0
        ${IShellLink::GetPath} $1 '(.r4,${NSIS_MAX_STRLEN},0,0).r3'
        ${If} $3 = 0
          StrCpy $LinkTarget $4
        ${EndIf}
      ${EndIf}
      ${IUnknown::Release} $2 ""
    ${EndIf}
    ${IUnknown::Release} $1 ""
  ${EndIf}
FunctionEnd
!macroend
!insertmacro ReadLinkTarget ""
!insertmacro ReadLinkTarget "un."

!macro ShortcutChoice option value default
  ClearErrors
  ReadRegDWORD ${value} HKCU "${ARP}" "${option}"
  ${If} ${Errors}
    StrCpy ${value} ${default}
  ${EndIf}
  ${GetOptions} $R0 "/${option}=" $0
  ${IfNot} ${Errors}
    ${If} $0 != "0"
    ${AndIf} $0 != "1"
      !insertmacro Refuse "/${option} 参数只能为 0 或 1。"
    ${EndIf}
    StrCpy ${value} $0
  ${EndIf}
  ClearErrors
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    !insertmacro Refuse "需要 Windows 10 或更高版本的 64 位系统。"
  ${EndIf}
  SetShellVarContext current
  SetRegView 64
  ReadRegDWORD $1 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $1 < 528040
    !insertmacro Refuse "请先安装 Microsoft .NET Framework 4.8 或更高版本。"
  ${EndIf}
  ReadRegStr $PreviousDir HKCU "${ARP}" "InstallLocation"
  ${If} $PreviousDir != ""
    ReadRegStr $2 HKCU "${ARP}" "UninstallString"
    ${If} $2 != '$\"$PreviousDir\Uninstall.exe$\"'
      !insertmacro Refuse "原安装目录与卸载记录不一致，请先核实原有安装。"
    ${EndIf}
    ${If} $INSTDIR != "${TARGET}"
    ${AndIf} $INSTDIR != $PreviousDir
      !insertmacro Refuse "更换安装位置前请先卸载旧版。卸载会保留本机档案。"
    ${EndIf}
    StrCpy $INSTDIR $PreviousDir
    ReadRegStr $2 HKCU "${ARP}" "DisplayVersion"
    ${VersionCompare} "$2" "${VERSION}" $3
    ${If} $3 == 1
      !insertmacro Refuse "已安装更高版本的云栈。"
    ${EndIf}
  ${EndIf}
  ${GetParameters} $R0
  !insertmacro ShortcutChoice STARTMENU $MenuChoice 1
  !insertmacro ShortcutChoice DESKTOP $DesktopChoice 0
  !insertmacro RequireClosed
FunctionEnd

Function ShowDirectory
  ${If} $PreviousDir != ""
    SendMessage $mui.DirectoryPage.Text ${WM_SETTEXT} 0 "STR:已检测到云栈，升级或重新安装将沿用原目录。如需更换位置，请先卸载旧版，卸载会保留本机档案。"
    SendMessage $mui.DirectoryPage.Directory ${EM_SETREADONLY} 1 0
    EnableWindow $mui.DirectoryPage.BrowseButton 0
  ${EndIf}
FunctionEnd

Function ValidateDirectory
  StrCpy $ValidationError "请选择本机磁盘上的专用文件夹。"
  StrCpy $0 $INSTDIR 2 1
  StrCmp $0 ":\" 0 dirInvalid
  ; The NSIS GetFullPathName instruction requires an existing directory.
  System::Call 'kernel32::GetFullPathNameW(w "$INSTDIR", i ${NSIS_MAX_STRLEN}, w .r0, p 0) i.r1'
  IntCmp $1 3 dirInvalid dirInvalid
  StrCpy $ValidationError "目录路径过长，请选择较短的安装路径。"
  IntCmp $1 240 0 0 dirInvalid
  StrCpy $1 $0 1 -1
  ${If} $1 == "\"
    StrCpy $0 $0 -1
  ${EndIf}
  StrCpy $INSTDIR $0
  ${If} $PreviousDir != ""
    StrCpy $ValidationError "升级时请使用原安装目录。"
    StrCmp $PreviousDir $INSTDIR dirOK dirInvalid
  ${EndIf}
  ; Accept existing empty folders, including a folder created by Browse.
  StrCpy $ValidationError "此文件夹已有其他内容，请选择空文件夹或新建一个文件夹。"
  IfFileExists "$INSTDIR\*.*" scanDir
  IfFileExists "$INSTDIR" dirInvalid dirOK
  scanDir:
    FindFirst $0 $1 "$INSTDIR\*.*"
  scanNext:
    StrCmp $1 "" scanEnd
    StrCmp $1 "." scanSkip
    StrCmp $1 ".." scanSkip
    FindClose $0
    Return
  scanSkip:
    FindNext $0 $1
    Goto scanNext
  scanEnd:
    FindClose $0
  dirOK:
    StrCpy $ValidationError ""
  dirInvalid:
    ClearErrors
FunctionEnd

Function CheckDirectory
  Call ValidateDirectory
  ${If} $ValidationError != ""
    MessageBox MB_ICONEXCLAMATION|MB_OK "$ValidationError"
    Abort
  ${EndIf}
FunctionEnd

Function ShowShortcuts
  !insertmacro MUI_HEADER_TEXT "快捷方式" "选择打开云栈的方式"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    !insertmacro Refuse "无法显示快捷方式选项。"
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 22u "选择要为当前用户创建的快捷方式。两项都不勾选时，可从安装目录运行 YunZhan.exe。"
  Pop $0
  ${NSD_CreateCheckbox} 8u 32u 90% 14u "创建桌面快捷方式(&D)"
  Pop $DesktopBox
  ${NSD_SetState} $DesktopBox $DesktopChoice
  ${NSD_OnClick} $DesktopBox RememberChoices
  ${NSD_CreateCheckbox} 8u 54u 90% 14u "在开始菜单创建快捷方式(&S)"
  Pop $MenuBox
  ${NSD_SetState} $MenuBox $MenuChoice
  ${NSD_OnClick} $MenuBox RememberChoices
  ${If} $PreviousDir != ""
    ${NSD_CreateLabel} 0 86u 100% 26u "取消勾选会移除之前由安装程序创建的对应快捷方式。"
    Pop $0
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function RememberChoices
  Pop $0
  ${NSD_GetState} $DesktopBox $DesktopChoice
  ${NSD_GetState} $MenuBox $MenuChoice
FunctionEnd

; The previous installer created only the Start menu link and had no flags.
!macro InspectLink prefix option path legacy
  StrCpy $LinkTarget ""
  ClearErrors
  ReadRegDWORD $5 HKCU "${ARP}" "${option}"
  ${If} ${Errors}
    StrCpy $5 ${legacy}
  ${EndIf}
  ${If} $5 == 1
    StrCpy $0 "${path}"
    Call ${prefix}ReadLinkTarget
  ${EndIf}
  ClearErrors
!macroend

!macro CheckLink option path legacy choice
  ${If} ${choice} == 1
  ${AndIf} ${FileExists} "${path}"
    !insertmacro InspectLink "" ${option} "${path}" ${legacy}
    ${If} $PreviousDir == ""
    ${OrIf} $LinkTarget != "$INSTDIR\YunZhan.exe"
      StrCpy $ValidationError "已有同名项目，请取消对应选项或先将原文件改名。$\r$\n${path}"
      Return
    ${EndIf}
  ${EndIf}
!macroend

Function ValidateShortcuts
  StrCpy $ValidationError ""
  !insertmacro CheckLink STARTMENU "${LINK}" 1 $MenuChoice
  !insertmacro CheckLink DESKTOP "${DESKTOP_LINK}" 0 $DesktopChoice
FunctionEnd

Function CheckShortcuts
  ${NSD_GetState} $DesktopBox $DesktopChoice
  ${NSD_GetState} $MenuBox $MenuChoice
  Call ValidateShortcuts
  ${If} $ValidationError != ""
    MessageBox MB_ICONEXCLAMATION|MB_OK "$ValidationError"
    Abort
  ${EndIf}
FunctionEnd

!macro RemoveLink prefix option path legacy
  ${If} ${FileExists} "${path}"
    !insertmacro InspectLink "${prefix}" ${option} "${path}" ${legacy}
    ${If} $LinkTarget == "$INSTDIR\YunZhan.exe"
      Delete "${path}"
      ${If} ${Errors}
        !insertmacro Refuse "无法移除快捷方式，请检查文件是否被占用。$\r$\n${path}"
      ${EndIf}
    ${EndIf}
  ${EndIf}
!macroend

!macro ApplyLink option path legacy choice
  ClearErrors
  ${If} ${choice} == 1
    CreateShortcut "${path}" "$INSTDIR\YunZhan.exe"
    ${If} ${Errors}
      !insertmacro Refuse "创建快捷方式失败。$\r$\n${path}"
    ${EndIf}
  ${ElseIf} $PreviousDir != ""
    !insertmacro RemoveLink "" ${option} "${path}" ${legacy}
  ${EndIf}
!macroend

Section "云栈" Main
  !insertmacro RequireClosed
  ; Silent installs skip the page callbacks. Recheck before writing any files.
  Call ValidateDirectory
  ${If} $ValidationError == ""
    Call ValidateShortcuts
  ${EndIf}
  ${If} $ValidationError != ""
    !insertmacro Refuse "$ValidationError"
  ${EndIf}
  ClearErrors
  SetOutPath "$INSTDIR"
  ${If} ${Errors}
    !insertmacro Refuse "无法创建安装目录，请选择当前用户可以写入的位置。"
  ${EndIf}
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
  ${If} ${Errors}
    !insertmacro Refuse "无法写入卸载程序。"
  ${EndIf}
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
    !insertmacro Refuse "安装未能完成，请检查所选目录和当前用户的写入权限。"
  ${EndIf}
  ; Keep the uninstaller available even if a shortcut folder is read-only.
  !insertmacro ApplyLink STARTMENU "${LINK}" 1 $MenuChoice
  WriteRegDWORD HKCU "${ARP}" "STARTMENU" $MenuChoice
  ${If} ${Errors}
    !insertmacro Refuse "无法保存开始菜单快捷方式选项。"
  ${EndIf}
  !insertmacro ApplyLink DESKTOP "${DESKTOP_LINK}" 0 $DesktopChoice
  WriteRegDWORD HKCU "${ARP}" "DESKTOP" $DesktopChoice
  ${If} ${Errors}
    !insertmacro Refuse "无法保存桌面快捷方式选项。"
  ${EndIf}
SectionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  ReadRegStr $1 HKCU "${ARP}" "InstallLocation"
  ReadRegStr $2 HKCU "${ARP}" "UninstallString"
  ${If} $1 == ""
  ${OrIf} $1 != $INSTDIR
  ${OrIf} $2 != '$\"$INSTDIR\Uninstall.exe$\"'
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
  !insertmacro RemoveLink "un." STARTMENU "${LINK}" 1
  !insertmacro RemoveLink "un." DESKTOP "${DESKTOP_LINK}" 0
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
