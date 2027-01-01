; Radiofrog – Installer (NSIS, wird auf Linux mit makensis gebaut)
; Installiert für den angemeldeten Benutzer nach %LOCALAPPDATA%\Programs\Radiofrog – ohne Administratorrechte,
. Startmenü, optional Desktop, Eintrag unter „Installierte Apps“.
; Aufruf: makensis -DVERSION=1.0.3 -DSRC=<Ordner mit Radiofrog.exe/-ARM64.exe/app.ico> -DOUT=<Setup.exe> radiofrog.nsi

Unicode true
!ifndef VERSION
  !define VERSION "0.0.0"
!endif
!define APP "Radiofrog"
!define APPDISPLAY "Radiofrog"
!define PUBLISHER "Linienblick"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Radiolist"

Name "${APPDISPLAY}"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\${APP}"
InstallDirRegKey HKCU "${UNINST_KEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ManifestDPIAware true
BrandingText "${APPDISPLAY} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APPDISPLAY}"
VIAddVersionKey "FileDescription" "${APPDISPLAY} Installer"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "${PUBLISHER}"

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"
Var PreviousInstallDir
Var LegacyInstallDir

!define MUI_ICON "${SRC}\app.ico"
!define MUI_UNICON "${SRC}\app.ico"
!define MUI_ABORTWARNING
; Bild links auf Willkommens-/Abschlussseite, kleines Logo oben rechts (tools/installer-art.mjs, doppelte Auflösung)
!define MUI_WELCOMEFINISHPAGE_BITMAP "${SRC}\sidebar.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "${SRC}\sidebar.bmp"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "${SRC}\header.bmp"
!define MUI_HEADERIMAGE_UNBITMAP "${SRC}\header.bmp"
!define MUI_WELCOMEPAGE_TITLE "Willkommen bei ${APPDISPLAY} ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "Radiofrog ist Sendesoftware für Webradio: Playlist mit Automation, Cartwall, mehrere Mikrofone ohne Mischpult, Stream und Aufnahme – gesteuert per Maus, Tastatur oder AKAI APC mini.$\r$\n$\r$\nDie Installation braucht keine Administratorrechte. Deine Einstellungen, Playlist und Cartwall bleiben bei einem Update erhalten.$\r$\n$\r$\nKlicke auf „Weiter“, um fortzufahren."
!define MUI_FINISHPAGE_RUN "$INSTDIR\Radiofrog.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Radiofrog jetzt starten"
!define MUI_COMPONENTSPAGE_NODESC

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_WELCOME
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "German"

Function .onInit
  StrCpy $PreviousInstallDir "$INSTDIR"
  StrCpy $LegacyInstallDir "0"
  ${GetFileName} "$INSTDIR" $0
  ${If} $0 == "Radiolist"
  ${OrIf} $0 == "Radioist"
  ${OrIf} $0 == "Sendewerk"
    StrCpy $LegacyInstallDir "1"
    ${GetParent} "$INSTDIR" $1
    StrCpy $INSTDIR "$1\Radiofrog"
  ${EndIf}
  ${IfNot} ${RunningX64}
  ${AndIfNot} ${IsNativeARM64}
    MessageBox MB_ICONSTOP "Radiofrog braucht ein 64-Bit-Windows (Intel/AMD oder ARM)."
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "Radiofrog braucht Windows 10 oder 11."
    Abort
  ${EndIf}
  ; .NET Framework 4.8 (ARM64-Version: 4.8.1) – in Windows 10 ab 1903 bzw. Windows 11 enthalten
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} ${IsNativeARM64}
    ${If} $0 < 533320
      MessageBox MB_YESNO|MB_ICONEXCLAMATION "Für Windows on ARM braucht Radiofrog .NET Framework 4.8.1 (in Windows 11 ab 22H2 enthalten).$\r$\nJetzt die Download-Seite von Microsoft öffnen?" IDNO +2
        ExecShell "open" "https://dotnet.microsoft.com/download/dotnet-framework/net481"
      Abort
    ${EndIf}
  ${ElseIf} $0 < 528040
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "Radiofrog braucht .NET Framework 4.8.$\r$\nJetzt die Download-Seite von Microsoft öffnen?" IDNO +2
      ExecShell "open" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    Abort
  ${EndIf}
FunctionEnd

Section "Radiofrog" SecMain
  SectionIn RO
  ; Move the old installation intact when the new destination is free.
  ${If} $LegacyInstallDir == "1"
  ${AndIf} $PreviousInstallDir != $INSTDIR
  ${AndIf} ${FileExists} "$PreviousInstallDir\*.*"
  ${AndIfNot} ${FileExists} "$INSTDIR\*.*"
    ClearErrors
    Rename "$PreviousInstallDir" "$INSTDIR"
    ${If} ${Errors}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Der bisherige Programmordner lässt sich nicht nach Radiofrog verschieben. Bitte Radiofrog beenden und den Installer erneut starten. Es wurden keine Daten gelöscht." /SD IDCANCEL IDRETRY retryMigration
      Abort
      retryMigration:
      ClearErrors
      Rename "$PreviousInstallDir" "$INSTDIR"
      ${If} ${Errors}
        Abort
      ${EndIf}
    ${EndIf}
  ${EndIf}
  SetOutPath "$INSTDIR"
  ; Läuft Radiofrog noch? Dann lässt sich die Exe nicht ersetzen.
  retry:
  ClearErrors
  ${If} ${FileExists} "$INSTDIR\Radiofrog.exe"
    Rename "$INSTDIR\Radiofrog.exe" "$INSTDIR\Radiofrog.exe.bak"
    ${If} ${Errors}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Radiofrog läuft noch. Bitte beenden und dann „Wiederholen“ wählen." IDRETRY retry
      Abort
    ${EndIf}
  ${EndIf}
  ${If} ${FileExists} "$INSTDIR\Radiolist.exe"
    ClearErrors
    Rename "$INSTDIR\Radiolist.exe" "$INSTDIR\Radiolist.exe.migration"
    ${If} ${Errors}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Die bisherige Programmversion läuft noch. Bitte beenden und dann Wiederholen wählen." IDRETRY retry
      Abort
    ${EndIf}
  ${EndIf}
  ${If} ${FileExists} "$INSTDIR\Sendewerk.exe"
    ClearErrors
    Rename "$INSTDIR\Sendewerk.exe" "$INSTDIR\Sendewerk.exe.migration"
    ${If} ${Errors}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Die bisherige Programmversion läuft noch. Bitte beenden und dann Wiederholen wählen." IDRETRY retry
      Abort
    ${EndIf}
  ${EndIf}
  ${If} ${IsNativeARM64}
    File "/oname=Radiofrog.exe" "${SRC}\Radiofrog-ARM64.exe"
  ${Else}
    File "${SRC}\Radiofrog.exe"
  ${EndIf}
  Delete "$INSTDIR\Radiofrog.exe.bak"
  Delete "$INSTDIR\Radiofrog.exe.old"
  File "${SRC}\app.ico"
  WriteUninstaller "$INSTDIR\Deinstallieren.exe"

  Delete "$SMPROGRAMS\Sendewerk.lnk"
  Delete "$DESKTOP\Sendewerk.lnk"
  Delete "$INSTDIR\Sendewerk.exe.migration"
  Delete "$INSTDIR\Sendewerk.exe"
  Delete "$INSTDIR\Sendewerk-ARM64.exe"
  Delete "$INSTDIR\Sendewerk.exe.old"
  Delete "$SMPROGRAMS\Radiolist.lnk"
  Delete "$DESKTOP\Radiolist.lnk"
  Delete "$INSTDIR\Radiolist.exe"
  Delete "$INSTDIR\Radiolist.exe.migration"
  CreateShortCut "$SMPROGRAMS\Radiofrog.lnk" "$INSTDIR\Radiofrog.exe" "" "$INSTDIR\Radiofrog.exe" 0 SW_SHOWNORMAL "" "Radiofrog – Sendesoftware"

  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APPDISPLAY}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\Radiofrog.exe"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Deinstallieren.exe"'
  WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Deinstallieren.exe" /S'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" 11000
  ; When the destination already existed, remove only known old program files.
  ; Never delete user files or recursively remove the previous directory.
  ${If} $LegacyInstallDir == "1"
  ${AndIf} $PreviousInstallDir != $INSTDIR
    Delete "$PreviousInstallDir\Sendewerk.exe"
    Delete "$PreviousInstallDir\Sendewerk-ARM64.exe"
    Delete "$PreviousInstallDir\Sendewerk.exe.old"
    Delete "$PreviousInstallDir\Radiolist.exe"
    Delete "$PreviousInstallDir\Radiofrog.exe"
    Delete "$PreviousInstallDir\Radiolist-ARM64.exe"
    Delete "$PreviousInstallDir\Radiofrog-ARM64.exe"
    Delete "$PreviousInstallDir\Radiolist.exe.old"
    Delete "$PreviousInstallDir\Radiofrog.exe.old"
    Delete "$PreviousInstallDir\app.ico"
    Delete "$PreviousInstallDir\Deinstallieren.exe"
    RMDir "$PreviousInstallDir"
    ${If} ${FileExists} "$PreviousInstallDir\*.*"
      MessageBox MB_OK|MB_ICONINFORMATION "Radiofrog ist im neuen Programmordner installiert. Im bisherigen Ordner liegen noch Dateien, die erhalten wurden: $PreviousInstallDir" /SD IDOK
    ${EndIf}
  ${EndIf}
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd

Section "Verknüpfung auf dem Desktop" SecDesktop
  CreateShortCut "$DESKTOP\Radiofrog.lnk" "$INSTDIR\Radiofrog.exe" "" "$INSTDIR\Radiofrog.exe" 0 SW_SHOWNORMAL "" "Radiofrog – Sendesoftware"
SectionEnd

Section "Uninstall"
  ; Programmdateien und Verknüpfungen entfernen
  Delete "$INSTDIR\Radiofrog.exe"
  Delete "$INSTDIR\Radiofrog.exe.old"
  Delete "$INSTDIR\Radiofrog.exe.bak"
  Delete "$INSTDIR\app.ico"
  Delete "$INSTDIR\Deinstallieren.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Radiofrog.lnk"
  Delete "$DESKTOP\Radiofrog.lnk"
  DeleteRegKey HKCU "${UNINST_KEY}"
  ; Eigene Daten nur auf Nachfrage (bei stiller Deinstallation nie) – Aufnahmen und Sendeprotokoll in Musik/Dokumente bleiben immer
  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Auch Einstellungen, Playlist, Cartwall und Zwischenspeicher von Radiofrog löschen?$\r$\n$\r$\nAufnahmen und Sendeprotokolle bleiben in jedem Fall erhalten." /SD IDNO IDNO keep
    RMDir /r "$APPDATA\Radiolist"
    RMDir /r "$LOCALAPPDATA\Radiolist"
  keep:
SectionEnd
