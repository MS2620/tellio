; Tellio for Windows installer (Inno Setup 6).
; Built by scripts/build-windows.ps1, which passes the version and folders:
;   ISCC /DAppVersion=0.1.0.42 /DSourceDir=..\publish\win-x64 /DOutputDir=..\publish installer\Tellio.iss
;
; Installs for the current user only (no admin prompt), into %LOCALAPPDATA%\Programs\Tellio,
; with a Start menu entry, an optional desktop shortcut and an uninstaller. Installing a newer
; build over an older one upgrades it in place; your settings live elsewhere and are kept.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

[Setup]
; Keep this AppId the same forever: Windows uses it to recognise upgrades.
AppId={{68237EE7-115B-4B60-B0E4-EF3C4C499FAE}
AppName=Tellio
AppVersion={#AppVersion}
AppVerName=Tellio {#AppVersion}
AppPublisher=Mauro Sousa
AppPublisherURL=https://ms2620.github.io/tellio-site
AppSupportURL=https://github.com/MS2620/tellio/issues
AppUpdatesURL=https://github.com/MS2620/tellio/releases
DefaultDirName={localappdata}\Programs\Tellio
DefaultGroupName=Tellio
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=Tellio-Setup-x64
SetupIconFile=..\src\Tellio.App\Assets\Tellio.ico
UninstallDisplayIcon={app}\Tellio.exe
UninstallDisplayName=Tellio
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
LicenseFile=..\..\LICENSE

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Clear out files from the previous build so nothing stale is left behind.
Type: filesandordirs; Name: "{app}\*"

[Icons]
Name: "{autoprograms}\Tellio"; Filename: "{app}\Tellio.exe"
Name: "{autodesktop}\Tellio"; Filename: "{app}\Tellio.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Tellio.exe"; Description: "{cm:LaunchProgram,Tellio}"; Flags: nowait postinstall skipifsilent
