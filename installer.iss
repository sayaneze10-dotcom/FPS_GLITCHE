[Setup]
AppName=FPS GLITCHE
AppVersion=1.0.0
AppPublisher=its_simo_pero
DefaultDirName={autopf}\FPS GLITCHE
DefaultGroupName=FPS GLITCHE
OutputDir=Output
OutputBaseFilename=FPSGLITCHE_Setup
SetupIconFile=Assets\FPSGLITCHE.ico
UninstallDisplayIcon={app}\FPSGLITCHE.exe
PrivilegesRequired=admin
Compression=lzma2
SolidCompression=yes
ArchitectureAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "dist\FPSGLITCHE.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "Assets\*"; DestDir: "{app}\Assets"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\FPS GLITCHE"; Filename: "{app}\FPSGLITCHE.exe"
Name: "{autodesktop}\FPS GLITCHE"; Filename: "{app}\FPSGLITCHE.exe"; IconFilename: "{app}\Assets\FPSGLITCHE.ico"

[Run]
Filename: "{app}\FPSGLITCHE.exe"; Description: "Launch FPS GLITCHE"; Flags: nowait postinstall skipifsilent
