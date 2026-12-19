#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{BAFC4E30-BA6A-48C0-84EE-151CD8855FC7}
AppName=Шпора
AppVersion={#AppVersion}
AppPublisher=aidaprintansk
AppPublisherURL=https://github.com/aidaprintansk/shpora
DefaultDirName={localappdata}\Programs\Shpora
DefaultGroupName=Шпора
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=Shpora-Setup
SetupIconFile=..\build\shpora.ico
UninstallDisplayIcon={app}\Shpora.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\ShporaNotes
CloseApplications=yes
RestartApplications=no
LicenseFile=..\LICENSE

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\Shpora-Portable.exe"; DestDir: "{app}"; DestName: "Shpora.exe"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Шпора"; Filename: "{app}\Shpora.exe"
Name: "{autodesktop}\Шпора"; Filename: "{app}\Shpora.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Shpora.exe"; Description: "{cm:LaunchProgram,Шпора}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Shpora', Value) then
      if CompareText(Value, '"' + ExpandConstant('{app}\Shpora.exe') + '"') = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Shpora');
end;
