Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"
!ifndef RELEASE_DIR
  !error "Pass /DRELEASE_DIR=/absolute/publish/path"
!endif
!ifndef VC_REDIST
  !error "Pass /DVC_REDIST=/absolute/vc_redist.x64.exe (scripts/fetch-vc-redist.sh)"
!endif
!ifndef OUTPUT_EXE
  !error "Pass /DOUTPUT_EXE=/absolute/output.exe"
!endif
Name "VR AI Director"
OutFile "${OUTPUT_EXE}"
InstallDir "$PROGRAMFILES64\VR AI Director"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
!ifndef VERSION
  !error "Pass /DVERSION=x.y.z (scripts/build-release.sh reads it from VRAIDetector.App.csproj)"
!endif
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "VR AI Director"
VIAddVersionKey "FileDescription" "VR AI Director Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "VR AI Director contributors"
!define MUI_ABORTWARNING
!ifdef APP_ICON
  !define MUI_ICON "${APP_ICON}"
  !define MUI_UNICON "${APP_ICON}"
!endif
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${RELEASE_DIR}/LICENSE.txt"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "VR AI Director requires 64-bit Windows."
    Abort
  ${EndIf}
  SetRegView 64
  ; A folder chosen with /D= (or in the wizard) is kept. Without one, an upgrade goes where the app already is.
  ${If} $INSTDIR == "$PROGRAMFILES64\VR AI Director"
    ReadRegStr $0 HKLM "Software\VR AI Director" "InstallPath"
    ${If} $0 != ""
      StrCpy $INSTDIR $0
    ${EndIf}
  ${EndIf}
FunctionEnd
Section "VR AI Director" SEC_APP
  SetShellVarContext all
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File /oname=Install-MediaRuntime.ps1 "${RELEASE_DIR}/prerequisites/Install-MediaRuntime.ps1"
  ; Microsoft's unchanged installer, used from the temporary folder only, so it is not left in Program Files.
  File /oname=vc_redist.x64.exe "${VC_REDIST}"
  DetailPrint "Verifying Microsoft media prerequisite..."
  nsExec::ExecToLog '"$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\Install-MediaRuntime.ps1"'
  Pop $0
  ${If} $0 == 3010
    SetRebootFlag true
    MessageBox MB_OK|MB_ICONINFORMATION "Microsoft's media runtime requires a Windows restart. Restart after setup before using capture."
  ${ElseIf} $0 != 0
    MessageBox MB_OK|MB_ICONSTOP "The Microsoft media prerequisite could not be verified or installed. Setup has stopped. Check the setup log, then download setup again and retry."
    Abort
  ${EndIf}
  ; Upgrading: the previous version's own uninstaller removes exactly the files it installed (user data lives elsewhere
  ; and is kept), so files a newer version no longer ships aren't left behind where nothing would ever remove them.
  ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
    DetailPrint "Removing the previous version's files..."
    ExecWait '"$INSTDIR\Uninstall.exe" /S _?=$INSTDIR'
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r "${RELEASE_DIR}/*"
  WriteRegStr HKLM "Software\VR AI Director" "InstallPath" "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\VR AI Director"
  CreateShortcut "$SMPROGRAMS\VR AI Director\VR AI Director.lnk" "$INSTDIR\VRAIDirector.exe" "" "$INSTDIR\VRAIDirector.exe" 0
  CreateShortcut "$SMPROGRAMS\VR AI Director\Uninstall.lnk" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director" "DisplayName" "VR AI Director"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director" "UninstallString" '"$INSTDIR\Uninstall.exe"' 
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director" "DisplayVersion" "${VERSION}"
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director" "NoRepair" 1
SectionEnd
Section "Uninstall"
  SetRegView 64
  SetShellVarContext all
  Delete "$SMPROGRAMS\VR AI Director\VR AI Director.lnk"
  Delete "$SMPROGRAMS\VR AI Director\Uninstall.lnk"
  RMDir "$SMPROGRAMS\VR AI Director"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\VR AI Director"
  DeleteRegKey HKLM "Software\VR AI Director"
  ; User preferences, prepared games and recordings live outside this folder and are retained.
  !include "${UNINSTALL_MANIFEST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
