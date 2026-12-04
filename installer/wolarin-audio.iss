; Inno Setup installer for Wolarin Audio (Windows x64)
; Aligned with the Wolarin ecosystem installer format.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

[Setup]
AppId={{D6E94F2A-8C3B-4A71-9E15-2B7F4C8A1D3E}
AppName=Wolarin Audio
AppVersion={#MyAppVersion}
AppPublisher=Wolarin
AppPublisherURL=https://wolarin.com
AppSupportURL=https://github.com/WolarinAI/wolarin_audio/issues
AppUpdatesURL=https://github.com/WolarinAI/wolarin_audio/releases
DefaultDirName={localappdata}\Programs\WolarinAudio
DefaultGroupName=Wolarin Audio
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=WolarinAudioSetup-{#MyAppVersion}-x64
SetupIconFile=..\src\WolarinAudio\Assets\WolarinAudio.ico
UninstallDisplayIcon={app}\WolarinAudio.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Launch Wolarin Audio with Windows / Запускать вместе с Windows"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\dist\self-contained\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Wolarin Audio"; Filename: "{app}\WolarinAudio.exe"
Name: "{autodesktop}\Wolarin Audio"; Filename: "{app}\WolarinAudio.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WolarinAudio"; ValueData: """{app}\WolarinAudio.exe"" --tray"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\WolarinAudio.exe"; Parameters: "--show"; Description: "{cm:LaunchProgram,Wolarin Audio}"; Flags: nowait postinstall skipifsilent
