; SlideBridge installer (Inno Setup 6). Per-user install, no admin / UAC needed.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
AppId={{B4E1C2D3-7A5F-4E8B-9C10-2D3E4F5A6B7C}
AppName=SlideBridge
AppVersion={#AppVersion}
AppVerName=SlideBridge {#AppVersion}
AppPublisher=SlideBridge
AppPublisherURL=https://github.com/akmalhakim-96/obsslideshow_ak
DefaultDirName={localappdata}\Programs\SlideBridge
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=SlideBridge
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=SlideBridge-Setup-{#AppVersion}
SetupIconFile=..\src\SlideBridge\icon.ico
UninstallDisplayIcon={app}\SlideBridge.exe
UninstallDisplayName=SlideBridge
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=force

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Mula SlideBridge bersama Windows"; GroupDescription: "Pilihan:"
Name: "desktopicon"; Description: "Ikon di desktop"; GroupDescription: "Pilihan:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\SlideBridge.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\SlideBridge"; Filename: "{app}\SlideBridge.exe"
Name: "{group}\Uninstall SlideBridge"; Filename: "{uninstallexe}"
Name: "{userdesktop}\SlideBridge"; Filename: "{app}\SlideBridge.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SlideBridge"; ValueData: """{app}\SlideBridge.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\SlideBridge.exe"; Description: "Jalankan SlideBridge sekarang"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill"; Parameters: "/IM SlideBridge.exe /F"; Flags: runhidden; RunOnceId: "KillSlideBridge"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\SlideBridge"
