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
ChangesAssociations=yes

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

[Registry]
Root: HKLM; Subkey: "Software\Classes\Madobe.Text"; ValueType: string; ValueData: "Madobe"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\Madobe.Text\DefaultIcon"; ValueType: string; ValueData: """{app}\madobe.exe"",0"
Root: HKLM; Subkey: "Software\Classes\Madobe.Text\shell\open\command"; ValueType: string; ValueData: """{app}\madobe.exe"" ""%1"""

; Advertise supported types without changing the user's default handler.
Root: HKLM; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Madobe"; ValueData: "Software\Madobe\Capabilities"; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Madobe"; Flags: uninsdeletekeyifempty
Root: HKLM; Subkey: "Software\Madobe\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Madobe"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Madobe\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Neovim GUI for Windows"
Root: HKLM; Subkey: "Software\Madobe\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\madobe.exe"",0"
#define OpenWith(str Ext) 'Root: HKLM; Subkey: "Software\Classes\.' + Ext + '\OpenWithProgids"; ValueType: string; ValueName: "Madobe.Text"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty' + NewLine + \
  'Root: HKLM; Subkey: "Software\Madobe\Capabilities\FileAssociations"; ValueType: string; ValueName: ".' + Ext + '"; ValueData: "Madobe.Text"'
#emit OpenWith("txt")
#emit OpenWith("md")
#emit OpenWith("markdown")
#emit OpenWith("log")
#emit OpenWith("csv")
#emit OpenWith("tsv")
#emit OpenWith("json")
#emit OpenWith("jsonc")
#emit OpenWith("xml")
#emit OpenWith("yaml")
#emit OpenWith("yml")
#emit OpenWith("toml")
#emit OpenWith("ini")
#emit OpenWith("cfg")
#emit OpenWith("conf")
#emit OpenWith("properties")
#emit OpenWith("html")
#emit OpenWith("htm")
#emit OpenWith("css")
#emit OpenWith("scss")
#emit OpenWith("js")
#emit OpenWith("jsx")
#emit OpenWith("mjs")
#emit OpenWith("cjs")
#emit OpenWith("ts")
#emit OpenWith("tsx")
#emit OpenWith("vue")
#emit OpenWith("svelte")
#emit OpenWith("c")
#emit OpenWith("h")
#emit OpenWith("cpp")
#emit OpenWith("hpp")
#emit OpenWith("cc")
#emit OpenWith("cxx")
#emit OpenWith("cs")
#emit OpenWith("fs")
#emit OpenWith("vb")
#emit OpenWith("java")
#emit OpenWith("kt")
#emit OpenWith("go")
#emit OpenWith("rs")
#emit OpenWith("swift")
#emit OpenWith("py")
#emit OpenWith("rb")
#emit OpenWith("php")
#emit OpenWith("lua")
#emit OpenWith("vim")
#emit OpenWith("sql")
#emit OpenWith("sh")
#emit OpenWith("bash")
#emit OpenWith("ps1")
#emit OpenWith("psm1")
#emit OpenWith("bat")
#emit OpenWith("cmd")

[Run]
Filename: "{autoprograms}\Madobe.lnk"; Description: "{cm:LaunchProgram,Madobe}"; Flags: shellexec postinstall skipifdoesntexist skipifsilent
Filename: "{autoprograms}\Madobe.lnk"; Flags: shellexec runasoriginaluser nowait skipifdoesntexist; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:MADOBEUPDATE|0}') = '1');
end;
