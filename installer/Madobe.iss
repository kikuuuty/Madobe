[Setup]
AppId=kikuuuty.Madobe
AppMutex=kikuuuty.Madobe.Running
SetupMutex=kikuuuty.Madobe.Setup
AppName=Madobe
AppVersion={#AppVersion}
AppPublisher=kikuuuty
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\Madobe
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\madobe.exe
SetupIconFile=..\src\madobe.ico
OutputBaseFilename=Madobe-{#AppVersion}-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Files]
Source: "{#StageDir}\madobe.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageDir}\madobe.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageDir}\fonts\MadobeIcons.otf"; DestDir: "{app}\fonts"; Flags: ignoreversion
Source: "{#StageDir}\fonts\NOTICE.txt"; DestDir: "{app}\fonts"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\fonts\MadobeIcons.ttf"

[Icons]
Name: "{autoprograms}\Madobe"; Filename: "{app}\madobe.exe"; WorkingDir: "%USERPROFILE%"

[Run]
Filename: "{autoprograms}\Madobe.lnk"; Description: "{cm:LaunchProgram,Madobe}"; Flags: shellexec postinstall skipifdoesntexist skipifsilent
Filename: "{autoprograms}\Madobe.lnk"; Flags: shellexec runasoriginaluser nowait skipifdoesntexist; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:MADOBEUPDATE|0}') = '1');
end;
