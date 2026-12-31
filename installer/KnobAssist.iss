; KnobAssist installer (Inno Setup 6)
; Build:  ISCC.exe /DAppVersion=1.2.1 /DEdition=-L /DSourceExe=..\publish\KnobAssist.exe installer\KnobAssist.iss
; Per-user install, no admin rights needed.

#ifndef AppVersion
  #define AppVersion "1.2.1"
#endif
#ifndef Edition
  #define Edition "-L"
#endif
#ifndef SourceExe
  #define SourceExe "..\publish\KnobAssist.exe"
#endif

#define AppName "KnobAssist"
#define AppExe "KnobAssist.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
; One AppId for both editions: installing one replaces the other (same folder, same startup entry).
AppId={{6F3C2B9E-4A1D-4E7B-9C55-8B2E1A7D0F42}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName}{#Edition} {#AppVersion}
AppPublisher=acheeseburgercodes
AppPublisherURL=https://github.com/acheeseburgercodes/knobassist
AppSupportURL=https://github.com/acheeseburgercodes/knobassist/issues
AppUpdatesURL=https://github.com/acheeseburgercodes/knobassist/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\publish
OutputBaseFilename={#AppName}{#Edition}-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}{#Edition} {#AppVersion}
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}{#Edition}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start KnobAssist when I sign in to Windows (runs in the tray)"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "{#AppExe}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value name the in-app "Open at sign-in" switch uses, so the two stay in sync.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: startup; Flags: uninsdeletevalue
; Old name from the Knob Mapper days.
Root: HKCU; Subkey: "{#RunKey}"; ValueName: "KnobMapper"; Flags: deletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open KnobAssist now"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Browser cache only. Settings in %APPDATA%\KnobAssist are kept.
Type: filesandordirs; Name: "{localappdata}\{#AppName}\WebView2"

[Code]
const
  WebView2Guid = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

procedure StopRunningApp();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe} /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(400);
end;

function HasWebView2(): Boolean;
var
  V: String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) and (V <> '') and (V <> '0.0.0.0')) or
    (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) and (V <> '') and (V <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if (CurStep = ssPostInstall) and (not HasWebView2()) and (not WizardSilent()) then
  begin
    if MsgBox('KnobAssist''s settings window needs the Microsoft Edge WebView2 Runtime, which is not installed on this PC.' + #13#10#13#10 +
              'The knob works without it, but Settings will not open. Open the download page now?',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://developer.microsoft.com/microsoft-edge/webview2/#download-section', '', '', SW_SHOWNORMAL, ewNoWait, Code);
  end;
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // The in-app switch can create the startup entry even if the installer task was unticked.
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKCU, '{#RunKey}', '{#AppName}');
end;
