Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
Name "Lumen VPN"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\Lumen VPN"
RequestExecutionLevel user
SetCompressor /SOLID lzma
VIProductVersion "0.6.0.0"
VIAddVersionKey "ProductName" "Lumen VPN"
VIAddVersionKey "FileDescription" "Lumen VPN Windows Setup"
VIAddVersionKey "FileVersion" "0.6.0"
VIAddVersionKey "ProductVersion" "0.6.0"
!define MUI_ICON "${APPICON}"
!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
    ${IfNot} ${IsNativeAMD64}
        MessageBox MB_ICONSTOP "This setup requires Windows x64."
        Abort
    ${EndIf}
FunctionEnd

Section "Lumen VPN and Start Menu shortcut" Program
    SectionIn RO
    SetShellVarContext current
    IfFileExists "$INSTDIR\LumenVPN.exe" 0 install
    ExecWait '"$INSTDIR\LumenVPN.exe" --before-uninstall' $0
    StrCmp $0 0 install
    MessageBox MB_ICONSTOP "Exit Lumen VPN and resolve any pending proxy recovery before installing."
    SetErrorLevel 2
    Abort
    install:
    SetOutPath "$INSTDIR"
    File "${APPDIR}\LumenVPN.exe"
    File "${APPDIR}\Microsoft.Web.WebView2.Core.dll"
    File "${APPDIR}\Microsoft.Web.WebView2.WinForms.dll"
    File "${APPDIR}\WebView2Loader.dll"
    File "${APPDIR}\WebView2-LICENSE.txt"
    SetOutPath "$INSTDIR\core"
    File "${APPDIR}\core\sing-box.exe"
    File "${APPDIR}\core\libcronet.dll"
    File "${APPDIR}\core\LICENSE"
    File "${APPDIR}\core\GPL-3.0.txt"
    File "${APPDIR}\core\Engine-Notices.txt"
    File "${APPDIR}\core\xray.exe"
    File "${APPDIR}\core\Xray-LICENSE.txt"
    SetOutPath "$INSTDIR\web"
    File "${APPDIR}\web\index.html"
    File "${APPDIR}\web\style.css"
    File "${APPDIR}\web\app.js"
    File "${APPDIR}\web\Inter-Variable.ttf"
    File "${APPDIR}\web\Inter-OFL.txt"
    File "${APPDIR}\web\logo.png"
    SetOutPath "$INSTDIR"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateDirectory "$SMPROGRAMS\Lumen VPN"
    CreateShortcut "$SMPROGRAMS\Lumen VPN\Lumen VPN.lnk" "$INSTDIR\LumenVPN.exe"
    CreateShortcut "$SMPROGRAMS\Lumen VPN\Uninstall Lumen VPN.lnk" "$INSTDIR\Uninstall.exe"
    WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "DisplayName" "Lumen VPN"
    WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "DisplayVersion" "0.6.0"
    WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "DisplayIcon" "$INSTDIR\LumenVPN.exe"
    WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
    WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "NoModify" 1
    WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN" "NoRepair" 1
SectionEnd

Section /o "Desktop shortcut" Desktop
    SetShellVarContext current
    CreateShortcut "$DESKTOP\Lumen VPN.lnk" "$INSTDIR\LumenVPN.exe"
SectionEnd

Section "Uninstall"
    SetShellVarContext current
    IfFileExists "$INSTDIR\LumenVPN.exe" 0 remove
    ExecWait '"$INSTDIR\LumenVPN.exe" --before-uninstall' $0
    StrCmp $0 0 remove
    MessageBox MB_ICONSTOP "Exit Lumen VPN and resolve any pending proxy recovery before uninstalling."
    SetErrorLevel 2
    Abort
    remove:
    Delete "$DESKTOP\Lumen VPN.lnk"
    Delete "$SMPROGRAMS\Lumen VPN\Uninstall Lumen VPN.lnk"
    Delete "$SMPROGRAMS\Lumen VPN\Lumen VPN.lnk"
    RMDir "$SMPROGRAMS\Lumen VPN"
    Delete "$INSTDIR\LumenVPN.exe"
    Delete "$INSTDIR\Microsoft.Web.WebView2.Core.dll"
    Delete "$INSTDIR\Microsoft.Web.WebView2.WinForms.dll"
    Delete "$INSTDIR\WebView2Loader.dll"
    Delete "$INSTDIR\WebView2-LICENSE.txt"
    Delete "$INSTDIR\core\sing-box.exe"
    Delete "$INSTDIR\core\libcronet.dll"
    Delete "$INSTDIR\core\LICENSE"
    Delete "$INSTDIR\core\GPL-3.0.txt"
    Delete "$INSTDIR\core\Engine-Notices.txt"
    Delete "$INSTDIR\core\xray.exe"
    Delete "$INSTDIR\core\Xray-LICENSE.txt"
    RMDir "$INSTDIR\core"
    Delete "$INSTDIR\web\index.html"
    Delete "$INSTDIR\web\style.css"
    Delete "$INSTDIR\web\app.js"
    Delete "$INSTDIR\web\Inter-Variable.ttf"
    Delete "$INSTDIR\web\Inter-OFL.txt"
    Delete "$INSTDIR\web\logo.png"
    RMDir "$INSTDIR\web"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\LumenVPN"
SectionEnd
