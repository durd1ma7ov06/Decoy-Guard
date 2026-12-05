#define MyAppName "DecoyGuard"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "DecoyGuard Security"
#define MyAppExeName "DecoyGuard.Desktop.exe"

[Setup]
AppId={{8F9E2A41-6B3C-4D5E-9A1B-2C3D4E5F6A7B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\publish\installer
OutputBaseFilename=DecoyGuard-Setup-x64
SetupIconFile=..\src\DecoyGuard.Desktop\Assets\DecoyGuard.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Ish stolida yorliq yaratish (Desktop shortcut)"; GroupDescription: "Qo'shimcha:"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\Desktop\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\publish\win-x64\Api\*"; DestDir: "{app}\Api"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\publish\win-x64\MonitorService\*"; DestDir: "{app}\MonitorService"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Install-MonitorService.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "Uninstall-MonitorService.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\scripts\Uninstall-MonitorService.ps1"""; Flags: runhidden; RunOnceId: "StopDecoyGuardMonitor"

