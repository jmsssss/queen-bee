[Setup]
AppId=io.queenbee.desktop
AppName=Queen Bee
AppVersion=0.4.0
DefaultDirName={localappdata}\Programs\Queen Bee
DefaultGroupName=Queen Bee
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts\0.4.0
OutputBaseFilename=QueenBee-win-x64-setup-dev
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\QueenBee.Desktop.exe
[Files]
Source: "..\artifacts\0.4.0\win-x64\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Queen Bee"; Filename: "{app}\QueenBee.Desktop.exe"; WorkingDir: "{app}"
Name: "{group}\Queen Bee Fixture"; Filename: "{app}\QueenBee.Desktop.exe"; Parameters: "--lab --examples"; WorkingDir: "{app}"
Name: "{group}\Queen Bee Agent"; Filename: "{app}\QueenBee.Agent.exe"; Parameters: "--appium"; WorkingDir: "{app}"
