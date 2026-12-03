; Per-user installer for Integra. Version and the published folder come from the
; release workflow: ISCC /DAppVersion=0.1.0 /DAppVersionNumeric=0.1.0 /DSourceDir=publish
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppVersionNumeric
  #define AppVersionNumeric "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
AppId={{6F2B8C1E-4D7A-4C3B-9E15-7A1D3B0C9F42}
AppName=Integra
AppVersion={#AppVersion}
AppPublisher=Stephen Stirling
AppCopyright=© Stephen Stirling
VersionInfoVersion={#AppVersionNumeric}
VersionInfoCompany=Stephen Stirling
VersionInfoProductName=Integra
VersionInfoCopyright=© Stephen Stirling
AppPublisherURL=https://github.com/stephenstirling/integra
DefaultDirName={localappdata}\Programs\Integra
DefaultGroupName=Integra
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\installer-out
OutputBaseFilename=Integra-{#AppVersion}-win-x64-setup
SetupIconFile=..\src\Integra\Assets\integra.ico
UninstallDisplayIcon={app}\Integra.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\Integra"; Filename: "{app}\Integra.exe"
Name: "{autodesktop}\Integra"; Filename: "{app}\Integra.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\Integra.exe"; Description: "Open Integra"; Flags: nowait postinstall skipifsilent
; A silent run is an automatic update: bring Integra back so it keeps running in the tray.
Filename: "{app}\Integra.exe"; Parameters: "--minimized"; Flags: nowait; Check: WizardSilent

[UninstallRun]
; Integra keeps running in the notification area: close it, then remove its sign-in start entry and notification
; registration (Integra.exe --uninstall-cleanup), so nothing is left pointing at the deleted program.
Filename: "{app}\Integra.exe"; Parameters: "--quit"; Flags: runhidden waituntilterminated; RunOnceId: "QuitIntegra"
Filename: "{app}\Integra.exe"; Parameters: "--uninstall-cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "CleanUpIntegra"

[Code]
// Integra keeps running in the notification area; ask it to close before its files are replaced.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\Integra.exe')) then
  begin
    Exec(ExpandConstant('{app}\Integra.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1500);
  end;
end;

// Backstop for --uninstall-cleanup: Windows would otherwise try to start the deleted Integra.exe at every sign-in.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usPostUninstall then
    if RegQueryStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Integra', Command) then
      if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Command)) > 0 then
        RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Integra');
end;
