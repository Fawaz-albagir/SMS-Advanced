; Inno Setup 6 script. Build with:
;   ISCC.exe /DAppVersion=1.0.0 /DPublishDir=..\artifacts\publish SchoolManagementSystem.iss
; (scripts\Build-Release.ps1 does this for you.) Output: ..\release\SchoolManagementSystem_Setup.exe

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

#define AppName "School Management System"
#define AppExe "SchoolManagementSystem.exe"
#define DataDir "{commonappdata}\SchoolManagementSystem"

[Setup]
AppId={{B7E2C1A4-5D3F-4B86-9A21-6F0C8E4D7A13}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=School Management System
DefaultDirName={autopf}\SchoolManagementSystem
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=admin
OutputDir=..\release
OutputBaseFilename=SchoolManagementSystem_Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
; Setup and uninstall warn the user if the application is open (same name the app's single-instance mutex uses).
AppMutex=Global\SchoolManagementSystem.SingleInstance
; School data lives OUTSIDE the install folder, so upgrades and uninstalls never touch it.

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
; Arabic.isl is an unofficial translation that does not ship with Inno Setup. If you add it to Inno's Languages
; folder the installer offers Arabic too; otherwise the build simply skips it.
#if FileExists(CompilerPath + "Languages\Arabic.isl")
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Dirs]
; Data folders. "uninsneveruninstall" = the uninstaller never removes them automatically.
; "users-modify" lets every standard Windows user read and write the school data.
Name: "{#DataDir}"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Database"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Backups"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Logs"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Reports"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Exports"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{#DataDir}\Attachments"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
; Self-contained publish output: the .NET runtime is included, so users install nothing else and need no internet.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Folder: String;
  DeleteData: Boolean;
begin
  if CurUninstallStep <> usPostUninstall then Exit;

  Folder := ExpandConstant('{#DataDir}');
  if not DirExists(Folder) then Exit;

  DeleteData := False;
  if HasParam('/DELETEDATA') then
    DeleteData := True   { explicit request on the command line (also works for silent uninstall) }
  else if not UninstallSilent() then
  begin
    { Default answer keeps the data: the school's records are removed only after two clear confirmations. }
    if MsgBox('The program has been removed.' + #13#10 + #13#10 +
              'Your school data (database, backups, reports, logos) is still stored in:' + #13#10 + Folder + #13#10 + #13#10 +
              'Keep this data? Choose Yes to keep it (recommended). Choose No to permanently delete it.',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDNO then
      DeleteData := MsgBox('This will permanently delete the school database and all backups stored in this folder.' + #13#10 +
                           'This cannot be undone. Delete everything?',
                           mbError, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  end;

  if DeleteData then
    DelTree(Folder, True, True, True);
end;
