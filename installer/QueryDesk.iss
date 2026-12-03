; =============================================================================
;  QueryDesk installer (Inno Setup 6)
;
;  Build with:   installer\build-installer.ps1 -Version 0.1.0
;  or manually:  dotnet publish QueryDesk -p:PublishProfile=win-x64
;                "ISCC.exe" /DAppVersion=0.1.0 installer\QueryDesk.iss
;
;  Output:       installer\output\QueryDesk-Setup-<version>-x64.exe
;
;  The app is framework-dependent: the .NET Desktop Runtime is NOT bundled
;  (keeps the installer small). Setup checks for it and offers the download page.
; =============================================================================

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#define AppName        "QueryDesk"
#define AppPublisher   "Rudra Softtech LLP"
#define AppUrl         "https://github.com/rudrasofttech/QueryDesk"
#define AppExe         "QueryDesk.exe"
#define RuntimeMajor   "9"
#define PublishDir     "..\QueryDesk\bin\publish\win-x64"

[Setup]
; AppId identifies the product for upgrades and uninstall. NEVER change it after the first release.
AppId={{7584E3F3-9536-40E3-BE86-49D409F6B073}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}

DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
SetupIconFile=..\QueryDesk\Assets\QueryDesk.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}

OutputDir=output
OutputBaseFilename=QueryDesk-Setup-{#AppVersion}-x64

Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

; 64-bit Windows 10 or later
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

; Per-user install by default (no admin prompt); the user can choose "all users" instead.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; Close a running QueryDesk before upgrading files.
CloseApplications=yes
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "sqlassoc"; Description: "Add QueryDesk to ""Open with"" for .sql files"; GroupDescription: "File associations:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Offers QueryDesk in "Open with" for .sql files without taking over the user's existing default (e.g. SSMS).
Root: HKA; Subkey: "Software\Classes\.sql\OpenWithProgids"; ValueType: string; ValueName: "QueryDesk.sql"; ValueData: ""; Flags: uninsdeletevalue; Tasks: sqlassoc
Root: HKA; Subkey: "Software\Classes\QueryDesk.sql"; ValueType: string; ValueName: ""; ValueData: "SQL Script"; Flags: uninsdeletekey; Tasks: sqlassoc
Root: HKA; Subkey: "Software\Classes\QueryDesk.sql\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"; Tasks: sqlassoc
Root: HKA; Subkey: "Software\Classes\QueryDesk.sql\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: sqlassoc

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; Uninstall leaves %APPDATA%\QueryDesk (settings, saved connections, workspace) in place on purpose,
; so reinstalling or upgrading never loses the user's connections.

[Code]
{ True if any Microsoft.WindowsDesktop.App <RuntimeMajor>.x runtime is installed (64-bit). }
function IsDesktopRuntimeInstalled: Boolean;
var
  FindRec: TFindRec;
  BaseDir: String;
begin
  Result := False;
  BaseDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\');
  if FindFirst(BaseDir + '{#RuntimeMajor}.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not IsDesktopRuntimeInstalled then
  begin
    if SuppressibleMsgBox(
         'QueryDesk needs the .NET {#RuntimeMajor} Desktop Runtime (x64), which was not found on this PC.' + #13#10 + #13#10 +
         'Open the download page now? Setup will continue, and QueryDesk will start once the runtime is installed.',
         mbConfirmation, MB_YESNO, IDYES) = IDYES then
    begin
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/{#RuntimeMajor}.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end;
  end;
end;
