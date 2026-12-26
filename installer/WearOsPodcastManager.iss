#define AppName "Pixel Watch Podcast Manager"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppPublisher "superchilpil"
#define AppExeName "PixelWatchPodcastManager.exe"

[Setup]
AppId={{D8A3B1F4-91C5-4D32-9D1E-7F2C1B6A4E90}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\Pixel Watch Podcast Manager
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
OutputDir=installer-output
OutputBaseFilename=PixelWatchPodcastManager-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\PixelWatchPodcastManager.App\Assets\WearOsPodcastManager.ico
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
DisableProgramGroupPage=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: postinstall nowait skipifsilent
