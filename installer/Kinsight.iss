; Kinsight installer (Inno Setup 6). Built by build.ps1 or the GitHub workflow.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{8F2C6B1E-5A7D-4C3B-9E21-7A4D2B9C1F63}
AppName=Kinsight
AppVersion={#AppVersion}
AppVerName=Kinsight {#AppVersion}
AppPublisher=Kinsight
DefaultDirName={autopf}\Kinsight
DefaultGroupName=Kinsight
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=Kinsight-Setup-{#AppVersion}
SetupIconFile=..\assets\kinsight.ico
UninstallDisplayIcon={app}\Kinsight.App.exe
UninstallDisplayName=Kinsight
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Kinsight"; Filename: "{app}\Kinsight.App.exe"
Name: "{autodesktop}\Kinsight"; Filename: "{app}\Kinsight.App.exe"; Tasks: desktopicon

[Run]
Filename: "{sys}\sc.exe"; Parameters: "create Kinsight binPath= ""{app}\Kinsight.Service.exe"" start= auto DisplayName= ""Kinsight Activity Service"""; Flags: runhidden waituntilterminated; StatusMsg: "Installing the Kinsight service..."
Filename: "{sys}\sc.exe"; Parameters: "description Kinsight ""Records activity on this PC for the Kinsight dashboard."""; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "failure Kinsight reset= 86400 actions= restart/3000/restart/3000/restart/10000"; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "start Kinsight"; Flags: runhidden waituntilterminated; StatusMsg: "Starting Kinsight..."
Filename: "{app}\Kinsight.App.exe"; Description: "Open Kinsight and create your password"; Flags: postinstall nowait skipifsilent

[Code]
procedure RunHidden(const Exe, Params: String);
var
  Code: Integer;
begin
  Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure StopKinsight();
begin
  RunHidden(ExpandConstant('{sys}\sc.exe'), 'stop Kinsight');
  Sleep(2500);
  RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Kinsight.Agent.exe');
  RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Kinsight.App.exe');
  RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Kinsight.Service.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // Upgrading: stop the running copy so its files can be replaced.
  StopKinsight();
  Result := '';
end;

procedure RemovePolicy(const Key, Value: String);
begin
  RegDeleteValue(HKLM64, Key, Value);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopKinsight();
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'delete Kinsight');
    // Undo "block private browsing" if it was turned on.
    RemovePolicy('SOFTWARE\Policies\Google\Chrome', 'IncognitoModeAvailability');
    RemovePolicy('SOFTWARE\Policies\Microsoft\Edge', 'InPrivateModeAvailability');
    RemovePolicy('SOFTWARE\Policies\BraveSoftware\Brave', 'IncognitoModeAvailability');
    RemovePolicy('SOFTWARE\Policies\Mozilla\Firefox', 'DisablePrivateBrowsing');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    if MsgBox('Also delete all recorded activity and the Kinsight password?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{commonappdata}\Kinsight'), True, True, True);
  end;
end;
