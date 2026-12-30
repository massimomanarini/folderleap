; FolderLeap installer, for Inno Setup 6.3 or later.
;
; Build it after publishing the application (see docs/releasing.md):
;   build\package.ps1 -PublishDir artifacts\publish -OutputDir artifacts\release
; or directly:
;   ISCC.exe /DAppVersion=0.1.0 /DSourceDir=C:\path\to\publish installer\folderleap.iss
;
; What it does, and what it never does:
; - Installs for the current user only. No administrator rights, no UAC prompt.
; - Program files go to  %LOCALAPPDATA%\Programs\FolderLeap   (this installer owns that folder).
; - Settings and indexes are in  %LOCALAPPDATA%\FolderLeap     (written by the program, NOT by the installer).
;   The two folders are different on purpose. An update never touches the second one;
;   uninstalling leaves it in place unless the user explicitly asks to remove it.
; - The archives indexed by FolderLeap are never read, written or removed by this installer.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

; The version resource of the setup program accepts numbers only: "0.2.0-beta.1" becomes "0.2.0" there.
; Everywhere else (file name, Apps list) the full version is shown.
#define DashPos Pos("-", AppVersion)
#if DashPos > 0
  #define AppVersionNumeric Copy(AppVersion, 1, DashPos - 1)
#else
  #define AppVersionNumeric AppVersion
#endif

#define AppName "FolderLeap"
#define AppExe "FolderLeap.exe"
#define AppPublisher "Massimo Manarini"
#define AppUrl "https://github.com/massimomanarini/folderleap"

[Setup]
; Fixed forever: it is how Windows recognizes an update of the same program. Never change it.
AppId={{1300501B-5026-4AB2-84AE-683F623A0BF0}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersionNumeric}

; Per-user install, no elevation, and no way to ask for it.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=yes

LicenseFile=..\LICENSE
SetupIconFile=..\src\FolderLeap.App\Assets\folderleap.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

; A running FolderLeap is closed by the [Code] section below, so the Restart Manager is not needed.
CloseApplications=no
RestartApplications=no

OutputDir=..\artifacts\release
OutputBaseFilename={#AppName}-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
en.RemoveData=Do you also want to remove your FolderLeap settings and saved indexes?%n%nThey are in:%n%1%n%nChoose No to keep them for a future installation. Your archives are never touched in either case.
it.RemoveData=Rimuovere anche le impostazioni e gli indici salvati di FolderLeap?%n%nSi trovano in:%n%1%n%nScegliere No per conservarli per una prossima installazione. Gli archivi non vengono toccati in nessun caso.

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\NOTICE"; DestDir: "{app}"; DestName: "NOTICE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Registry]
; "Start with Windows" is switched on and off by the program itself (Settings). The installer does not
; create the value; it only makes sure that uninstalling removes it, so nothing is left pointing to a missing file.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: dontcreatekey uninsdeletevalue

[Code]
// Ends a running FolderLeap of the current user. The program keeps no unsaved state:
// settings and indexes are always written to a temporary file first and then swapped in.
procedure CloseRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'),
    '/F /IM {#AppExe} /FI "USERNAME eq ' + GetUserNameString() + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  // The exit code is not checked: "no such process" is the normal case.
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRunningApp();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseRunningApp();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  // User data lives outside the install folder. Keep it unless the user says otherwise;
  // a silent uninstall never asks and never removes it.
  DataDir := ExpandConstant('{localappdata}\{#AppName}');
  if UninstallSilent() or not DirExists(DataDir) then
    Exit;
  if MsgBox(FmtMessage(CustomMessage('RemoveData'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(DataDir, True, True, True);
end;
