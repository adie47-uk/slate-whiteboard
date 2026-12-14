Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"

!ifndef VERSION
  !error "Pass VERSION, ARCH, PUBLISH_DIR, OUTPUT_FILE, APP_ROOT and UNINSTALL_FILES."
!endif
!define APP_KEY "Software\adie47-uk\SlateWhiteboard"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\adie47-uk.SlateWhiteboard"

Name "Slate Whiteboard ${VERSION}"
OutFile "${OUTPUT_FILE}"
InstallDir "$LOCALAPPDATA\Programs\Slate Whiteboard"
InstallDirRegKey HKCU "${APP_KEY}" "InstallDir"
RequestExecutionLevel user
ManifestDPIAware true
ManifestSupportedOS all
SetCompressor /SOLID lzma
SetCompressorDictSize 32
BrandingText "Slate Whiteboard - a quiet place for your ideas"
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "Slate Whiteboard"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "Slate Whiteboard per-user installer"
VIAddVersionKey /LANG=1033 "CompanyName" "Slate contributors"
VIAddVersionKey /LANG=1033 "LegalCopyright" "2026 Adie (adie47-uk) and Slate contributors"

!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Install Slate, a native Windows 11 whiteboard with an infinite canvas.$\r$\n$\r$\nSetup adds a Start menu entry and an optional desktop shortcut. It installs for your Windows user without administrator access.$\r$\n$\r$\nYour saved boards and settings are kept when you update or uninstall."
!define MUI_FINISHPAGE_RUN "$INSTDIR\Slate.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open Slate"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${APP_ROOT}/LICENSE"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro DefineCloseCheck Prefix
Function ${Prefix}CheckSlateClosed
  close_retry:
    UserInfo::GetName
    Pop $0
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\Slate.Desktop.$0") p.r1'
    IntCmp $1 0 close_done
    System::Call 'kernel32::CloseHandle(p r1)'
    IfSilent close_cancel
    MessageBox MB_OKCANCEL|MB_ICONINFORMATION "Please close Slate so it can finish saving your board, then choose OK to continue." IDOK close_retry
  close_cancel:
    SetErrorLevel 2
    Quit
  close_done:
FunctionEnd
!macroend
!insertmacro DefineCloseCheck ""
!insertmacro DefineCloseCheck "un."

Function .onInit
  SetShellVarContext current
  SetRegView 64
  ReadRegStr $0 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
  ${If} $0 < 22000
    IfSilent +2
    MessageBox MB_OK|MB_ICONSTOP "Slate requires Windows 11."
    SetErrorLevel 3
    Quit
  ${EndIf}
  !if "${ARCH}" == "win-arm64"
    ${IfNot} ${IsNativeARM64}
      IfSilent +2
      MessageBox MB_OK|MB_ICONSTOP "This installer is for Windows on ARM. Download the Intel/AMD x64 installer instead."
      SetErrorLevel 3
      Quit
    ${EndIf}
  !else
    ${IfNot} ${IsNativeAMD64}
      IfSilent +2
      MessageBox MB_OK|MB_ICONSTOP "This installer is for Intel/AMD PCs. Download the ARM64 installer for Windows on ARM."
      SetErrorLevel 3
      Quit
    ${EndIf}
  !endif
  Call CheckSlateClosed
FunctionEnd

Section "Slate and Start menu shortcuts (required)" MainSection
  SectionIn RO
  Call CheckSlateClosed
  SetOutPath "$INSTDIR"
  SetOverwrite on
  File /r "${PUBLISH_DIR}\*"
  IfErrors 0 files_ready
    IfSilent +2
    MessageBox MB_OK|MB_ICONSTOP "Setup could not copy Slate. Close the app and check that this folder is writable."
    SetErrorLevel 4
    Abort
  files_ready:
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${APP_KEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "Slate Whiteboard"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "Slate contributors"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\Slate.exe,0"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/adie47-uk/slate-whiteboard"
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" $0
  CreateDirectory "$SMPROGRAMS\Slate Whiteboard"
  CreateShortCut "$SMPROGRAMS\Slate Whiteboard\Slate Whiteboard.lnk" "$INSTDIR\Slate.exe" "" "$INSTDIR\Slate.exe" 0
  CreateShortCut "$SMPROGRAMS\Slate Whiteboard\Uninstall Slate.lnk" "$INSTDIR\Uninstall.exe"
  Delete "$DESKTOP\Slate Whiteboard.lnk"
SectionEnd

Section "Desktop shortcut" DesktopSection
  CreateShortCut "$DESKTOP\Slate Whiteboard.lnk" "$INSTDIR\Slate.exe" "" "$INSTDIR\Slate.exe" 0
SectionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  Call un.CheckSlateClosed
FunctionEnd

Section "Uninstall"
  Delete "$DESKTOP\Slate Whiteboard.lnk"
  Delete "$SMPROGRAMS\Slate Whiteboard\Slate Whiteboard.lnk"
  Delete "$SMPROGRAMS\Slate Whiteboard\Uninstall Slate.lnk"
  RMDir "$SMPROGRAMS\Slate Whiteboard"
  ; Generated from the published files. Delete owned files only, even if someone
  ; has chosen an install folder that also contains their own boards/documents.
  !include "${UNINSTALL_FILES}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  DeleteRegKey HKCU "${APP_KEY}"
SectionEnd
