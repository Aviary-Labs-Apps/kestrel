; Kestrel Windows Installer Script (Inno Setup 6.3+ / 7.x)
;
; Local build example:
;   dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o artifacts/publish
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" .\Kestrel.iss
;
; Optional preprocessor overrides:
;   /DMyAppVersion=0.1.0-beta.1 /DMyAppNumericVersion=0.1.0.0 /DSourceDir=artifacts\publish

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0-beta.1"
#endif

#ifndef MyAppNumericVersion
  #define MyAppNumericVersion "0.1.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "artifacts\publish"
#endif

#define MyAppName "Kestrel"
#define MyAppPublisher "Aviary Labs"
#define MyAppURL "https://github.com/Aviary-Labs-Apps/kestrel"
#define MyAppExeName "Kestrel.exe"

[Setup]
; Doubled opening brace escapes Inno Setup constant parsing so AppId stores {GUID}.
AppId={{58ADFDD1-14F5-46C0-ADC6-8159F6E9F143}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppNumericVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppNumericVersion}
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=LICENSE
OutputDir=Output
OutputBaseFilename=Kestrel-Setup-{#MyAppVersion}-win-x64
SetupIconFile=Assets\appicon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Kestrel requires administrator privileges for real-time ETW capture and Task Scheduler startup.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Kestrel"" /F"; Flags: runhidden; RunOnceId: "DeleteKestrelStartupTask"
