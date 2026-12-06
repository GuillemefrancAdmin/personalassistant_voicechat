; Inno Setup 6 script for the Personal Assistant Voicechat desktop app (client only: LiteLLM,
; Voice Studio, SearXNG and LM Studio run elsewhere and are not installed here).
; Built by installer\build-installer.ps1, which publishes the app and passes:
;   /DAppVersion=<x.y.z>  /DSourceDir=<published app folder>  /DOutputDir=<folder>
;
; Per-user install (no administrator rights) in %LOCALAPPDATA%\Programs\PersonalAssistantVoiceChat.
; One question only, when a copy is already installed: upgrade to this version (or reinstall / go back to it)?
; A silent install (/SILENT, /VERYSILENT) does not ask. /UPDATE (what the app's « Mettre à jour » passes, with /VERYSILENT):
; wait up to 30 s for the app to quit, and start the new version once installed.
; A fresh install receives a credential-free .env; an existing one is never replaced.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\installer-app"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish\installer"
#endif

#define AppName "Personal Assistant Voicechat"
; Setup's id: also names the uninstall entry Setup reads the installed version from.
#define AppGuid "6F1E8C2A-4B7D-4E39-9A51-3C2D7B8E9F10"
#define AppExe "PersonalAssistant.VoiceChat.App.exe"

[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=personalassistant_voicechat
DefaultDirName={autopf}\PersonalAssistantVoiceChat
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=lowest
; Inno Setup 6.5+ turns on Windows' RedirectionGuard by default, and a per-user (non-elevated) Setup passes it to the
; programs it starts, the app included, then to the app's children: « Se connecter à Google » runs nlm, whose uv Python
; sits behind a junction (cpython-3.13-windows-x86_64-none), and nlm failed with « untrusted mount point » (2026-12-05).
; The guard protects elevated installers from privilege escalation; this one is never elevated and writes only {app}.
RedirectionGuard=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=PersonalAssistantVoiceChat-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\icon\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=yes
; The running app (even hidden in the notification area) holds this mutex (App.InstanceName): Setup asks to quit it first.
AppMutex=PersonalAssistantVoiceChat
RestartApplications=no

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
fr.DesktopIcon=Créer une icône sur le Bureau
en.DesktopIcon=Create a desktop icon
fr.EditSettings=Modifier les réglages (.env)
en.EditSettings=Edit settings (.env)

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\env.template"; DestDir: "{app}"; DestName: ".env.example"; Flags: ignoreversion
; « Nouveautés » and « À propos »: the changelog, the licence and the third-party notices, read next to the exe.
Source: "{#SourceDir}\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
; « Lire les pages web »: Playwright's driver (node), run from disk next to the exe; it drives the installed Edge.
Source: "{#SourceDir}\.playwright\*"; DestDir: "{app}\.playwright"; Flags: ignoreversion recursesubdirs
; « Commandes vocales »: Vosk's native library and its runtime, kept next to the exe (not packed in the single file).
Source: "{#SourceDir}\lib*.dll"; DestDir: "{app}"; Flags: ignoreversion
; « Commandes vocales »: Vosk's French command model (deploy\command-model\download.ps1), when it was fetched.
Source: "{#SourceDir}\models\commands\*"; DestDir: "{app}\models\commands"; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist
; « Reconnaître les voix »: the speaker-embedding model (deploy\speaker-model\download.ps1).
Source: "{#SourceDir}\models\speaker\*"; DestDir: "{app}\models\speaker"; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist
; The built-in 3D head of the talking face.
Source: "{#SourceDir}\assets\face\*"; DestDir: "{app}\assets\face"; Flags: ignoreversion recursesubdirs
; Keep any client-specific configuration on updates and reinstalls.
Source: "{#SourceDir}\env.template"; DestDir: "{app}"; DestName: ".env"; Flags: onlyifdoesntexist uninsneveruninstall

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{group}\{cm:EditSettings}"; Filename: "{sys}\notepad.exe"; Parameters: """{app}\.env"""
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; An update started by the app (« Mettre à jour », /UPDATE): start the new version, without the startup greeting.
Filename: "{app}\{#AppExe}"; Parameters: "--restart"; WorkingDir: "{app}"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Code]
// /UPDATE: the app started this installer (silently) and is quitting to let it run.
function IsUpdate(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/UPDATE') = 0 then
      Result := True;
end;

// Waits up to 30 s for the closing app to release its single-instance mutex. InitializeSetup runs before Setup's own
// AppMutex check (checked on a real build), so that check then finds the app gone.
procedure WaitForAppToClose();
var
  I: Integer;
begin
  for I := 1 to 60 do
  begin
    if not CheckForMutexes('PersonalAssistantVoiceChat') then Exit;
    Sleep(500);
  end;
  Log('/UPDATE: the app still holds its mutex after 30 s');
end;

// The version installed now (the uninstall entry's DisplayVersion), or '' when none.
function InstalledVersion(): String;
var
  Key: String;
begin
  Result := '';
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppGuid}' + '}_is1';
  if not RegQueryStringValue(HKCU, Key, 'DisplayVersion', Result) then
    if not RegQueryStringValue(HKLM, Key, 'DisplayVersion', Result) then
      Result := '';
end;

// A copy is installed: ask whether to upgrade to this version (or reinstall it, or go back to it). No: Setup ends.
function InitializeSetup(): Boolean;
var
  Installed, Question: String;
  Old, New: Int64;
  Order: Integer;
begin
  Result := True;
  if IsUpdate() then WaitForAppToClose();
  Installed := Trim(InstalledVersion());
  if (Installed = '') or WizardSilent() then Exit;
  Order := 1;
  if StrToVersion(Installed, Old) and StrToVersion('{#AppVersion}', New) then
    Order := ComparePackedVersion(New, Old);
  if Order > 0 then
    Question := Format('{#AppName} %s est installé.'#13#10#13#10'Mettre à jour vers la version %s ?', [Installed, '{#AppVersion}'])
  else if Order = 0 then
    Question := Format('{#AppName} %s est déjà installé.'#13#10#13#10'Le réinstaller ?', [Installed])
  else
    Question := Format('Une version plus récente de {#AppName} est installée (%s).'#13#10#13#10'La remplacer par la version %s, plus ancienne ?', [Installed, '{#AppVersion}']);
  Result := MsgBox(Question, mbConfirmation, MB_YESNO) = IDYES;
end;
