; ============================================================
;  Hub — Script d'installation Inno Setup
;  Génère : installer\Output\Hub-Setup-<version>.exe
; ============================================================

#define AppName      "Hub"
; Version injectée par Build-Installer.ps1 (/DAppVersion=x.y.z, lue dans Hub.csproj)
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#define AppPublisher "Jérémy TURAZZI"
#define AppExeName   "Hub.exe"
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

[Setup]
AppId                    = {{6748CD16-CF12-4091-900A-6A8EA7A23219}
AppName                  = {#AppName}
AppVersion               = {#AppVersion}
AppPublisher             = {#AppPublisher}
AppPublisherURL          = https://github.com/jturazzi/hub
DefaultDirName           = {autopf}\{#AppName}
DefaultGroupName         = {#AppName}
UninstallDisplayName     = {#AppName}
UninstallDisplayIcon     = {app}\{#AppExeName}
OutputDir                = Output
OutputBaseFilename       = Hub-Setup-{#AppVersion}
SetupIconFile            = ..\hub.ico
Compression              = lzma2/ultra64
SolidCompression         = yes
WizardStyle              = modern
PrivilegesRequired       = admin
ArchitecturesInstallIn64BitMode = x64compatible
MinVersion               = 10.0
DisableProgramGroupPage  = yes
; Affiche la version dans Ajout/Suppression de programmes
VersionInfoVersion       = {#AppVersion}
; Refuse la mise à jour tant que Hub tourne (mutex créé par l'application)
AppMutex                 = Hub-SingleInstance
CloseApplications        = yes
RestartApplications      = no
VersionInfoCompany       = {#AppPublisher}
VersionInfoDescription   = {#AppName}

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

; ── Raccourcis ───────────────────────────────────────────────
[Tasks]
Name: "desktopicon"; \
  Description: "Créer un raccourci sur le bureau (tous les utilisateurs)"; \
  GroupDescription: "Raccourcis supplémentaires :"; \
  Flags: checkedonce

; ── Fichiers à installer ─────────────────────────────────────
[Files]
; Application publiée (sortie de dotnet publish), hors configuration et symboles
Source: "{#PublishDir}\*"; \
  DestDir: "{app}"; \
  Excludes: "hub.config.json,*.pdb,*.xml"; \
  Flags: ignoreversion recursesubdirs createallsubdirs

; Configuration : installée une seule fois, JAMAIS écrasée ni supprimée par une mise à jour / désinstallation.
; Pour un déploiement centralisé, préférer %ProgramData%\Hub\hub.config.json (prioritaire).
Source: "{#PublishDir}\hub.config.json"; \
  DestDir: "{app}"; \
  Flags: onlyifdoesntexist uninsneveruninstall

[Dirs]
Name: "{commonappdata}\Hub"

; ── Raccourcis créés ─────────────────────────────────────────
[Icons]
; Menu Démarrer
Name: "{group}\{#AppName}";             Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{group}\Désinstaller {#AppName}"; Filename: "{uninstallexe}"

; Bureau public (tous les utilisateurs)
Name: "{commondesktop}\{#AppName}"; \
  Filename: "{app}\{#AppExeName}"; \
  IconFilename: "{app}\{#AppExeName}"; \
  Tasks: desktopicon

; ── Lancement post-install ───────────────────────────────────
[Run]
Filename: "{app}\{#AppExeName}"; \
  Description: "Lancer {#AppName} maintenant"; \
  Flags: nowait postinstall skipifsilent

; ── Code Pascal : vérification et installation de .NET 8 ─────
[Code]

// Vérifie si .NET 8 Windows Desktop Runtime est installé
function IsDotNet8Installed: Boolean;
var
  KeyPath : String;
  Names   : TArrayOfString;
  i       : Integer;
begin
  Result  := False;
  KeyPath := 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';

  if RegGetValueNames(HKLM64, KeyPath, Names) then
  begin
    for i := 0 to GetArrayLength(Names) - 1 do
    begin
      if Copy(Names[i], 1, 2) = '8.' then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

// Runtime WebView2 Evergreen (inclus dans Windows 11, à installer sur certains Windows 10)
function IsWebView2Installed: Boolean;
var
  Version : String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'))
    or (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'))
    or (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

// Avertit l'utilisateur si un prérequis manque, sans bloquer l'installation.
// En mode silencieux (/SILENT, /VERYSILENT : déploiement GPO / SCCM) : aucune boîte de dialogue, journal uniquement.
procedure NotifyMissing(const Name, Url: String);
var
  ResultCode : Integer;
begin
  Log('Prérequis manquant : ' + Name);
  if WizardSilent then Exit;

  if MsgBox(
    'Hub nécessite ' + Name + ' pour fonctionner.' + #13#10 +
    'Il ne semble pas être installé sur ce poste.' + #13#10#13#10 +
    'Vous pouvez continuer l''installation et l''installer ensuite.' + #13#10 +
    'Voulez-vous ouvrir la page de téléchargement maintenant ?',
    mbInformation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', Url, '', '', SW_SHOW, ewNoWait, ResultCode);
  end;
end;

// Point d'entrée : vérifie les prérequis
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not IsDotNet8Installed then
    NotifyMissing('.NET 8 Desktop Runtime (x64)', 'https://dotnet.microsoft.com/download/dotnet/8.0');
  if not IsWebView2Installed then
    NotifyMissing('Microsoft Edge WebView2 Runtime', 'https://developer.microsoft.com/microsoft-edge/webview2/');
end;
