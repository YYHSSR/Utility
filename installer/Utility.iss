[Setup]
AppId={{6AA607C4-619B-4ED2-A35A-B191863D77EA}
AppName=Utility
AppVersion={#AppVersion}
AppPublisher=YYHSSR
AppPublisherURL=https://github.com/YYHSSR/Utility
AppSupportURL=https://github.com/YYHSSR/Utility/issues
AppUpdatesURL=https://github.com/YYHSSR/Utility/releases
DefaultDirName={autopf}\YYHSSR\Utility
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\Utility.exe
SetupIconFile=..\assets\Utility.ico
VersionInfoVersion={#AppVersion}
VersionInfoCompany=YYHSSR
#ifdef DirectLaunch
OutputBaseFilename=Utility-{#AppVersion}-win-x64
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
#else
OutputBaseFilename=Utility-{#AppVersion}-win-x64-Setup
PrivilegesRequired=admin
#endif
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
RestartApplications=no
CloseApplicationsFilter=Utility.exe,Utility.ElevatedWorker.exe,Utility.HardwareLauncher.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commonprograms}\Utility"; Filename: "{app}\Utility.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\Utility.exe"; Description: "{cm:LaunchProgram,Utility}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\Utility.ElevatedWorker.exe"; Parameters: "--remove-installation-hardware-tasks"; WorkingDir: "{app}"; RunOnceId: "RemoveUtilityHardwareTasks"

[CustomMessages]
english.FixedInstallDir=Utility requires the default installation folder under Program Files.
chinesesimplified.FixedInstallDir=Utility 必须使用 Program Files 下的默认安装目录。
#ifdef DirectLaunch
english.PreviewNeedsStandardUser=Open this file normally to try Utility, or use /ALLUSERS to install it.
chinesesimplified.PreviewNeedsStandardUser=请直接打开此文件试用 Utility，或使用 /ALLUSERS 安装。
english.PreviewLaunchFailed=Could not start Utility (Windows error %1).
chinesesimplified.PreviewLaunchFailed=无法启动 Utility（Windows 错误 %1）。
#endif

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

#ifdef DirectLaunch
function InitializeSetup: Boolean;
var
  Payload, Parameters, DiagnosticsPath: String;
  ExitCode: Integer;
begin
  Result := IsAdminInstallMode;
  if Result then
    Exit;

  if IsAdmin then
  begin
    SuppressibleMsgBox(CustomMessage('PreviewNeedsStandardUser'), mbError, MB_OK, IDOK);
    Exit;
  end;

  ExtractTemporaryFiles('{app}\*');
  Payload := ExpandConstant('{tmp}\') + '{app}';
  DiagnosticsPath := ExpandConstant('{param:UtilityDiagnostics|}');
  Parameters := '';
  if DiagnosticsPath <> '' then
    Parameters := '--diagnostics-export ' + AddQuotes(DiagnosticsPath);
  if not Exec(Payload + '\Utility.exe', Parameters, Payload, SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode) then
    SuppressibleMsgBox(FmtMessage(CustomMessage('PreviewLaunchFailed'), [IntToStr(ExitCode)]), mbError, MB_OK, IDOK)
  else
    Log('Utility direct launch exit code: ' + IntToStr(ExitCode));
end;
#endif

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(AddBackslash(WizardDirValue), AddBackslash(ExpandConstant('{autopf}\YYHSSR\Utility'))) <> 0 then
    Result := CustomMessage('FixedInstallDir');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usPostUninstall then
    if RegQueryStringValue(HKCU, RunKey, 'Utility', Command) then
      if CompareText(Command, '"' + ExpandConstant('{app}\Utility.exe') + '" --tray') = 0 then
        RegDeleteValue(HKCU, RunKey, 'Utility');
end;
