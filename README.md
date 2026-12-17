# Hub

A Windows desktop portal giving access to internal web applications, designed for **shared Windows sessions**.

*Version française : [README-fr.md](README-fr.md)*

---

## Problem

On a shared workstation, multiple users run under the **same Windows account**. A standard browser (Chrome, Edge…) does not isolate sessions: the next user inherits cookies, open mailboxes and saved passwords from the previous one.

Hub solves this by:

- **Mandatory AD authentication** on every launch, with a pre-check (LDAP port 389 + LDAP bind) to make sure the domain controller is reachable
- **WebView2 cache isolated by SID**: each AD user has their own browsing profile stored in `%LocalAppData%\Hub\Cache\{SID}\`
- **Explicit or automatic (idle) sign-out**: closes all active web sessions
- **Audit trail**: every login, sign-out, profile add and profile removal is written to a monthly CSV log (local + optional central share)

---

## Features

### Authentication
- LDAP / Active Directory authentication (signed and sealed Kerberos/NTLM)
- **AD reachability check** before the attempt (TCP 389 + LDAP bind, no ICMP ping which is often firewalled): clear message when the server is unreachable instead of a misleading "invalid credentials"
- **Local brute-force throttling**: the form is locked for a while after N failures (`MaxLoginAttempts`, `LockoutSeconds`)
- Previously signed-in accounts remembered (DPAPI-encrypted file, atomic writes)
- Quick selection from a drop-down list
- Configurable **"First connection"** link
- Removing a profile also deletes its WebView2 cache

### Embedded browser
- Independent **multi-tab** browsing: each tab has its own WebView2 instance and history
- **`target="_blank"` / `window.open` links** open in a new Hub tab (same isolated profile, `window.opener` preserved for SSO / OAuth)
- Optional **host allowlist** (`AllowedHosts`): any other address is blocked with an explicit page
- **Internal home page** with a grid of favorite cards
- **Auto-open on startup** for favorites flagged `OpenOnStartup` (background preloading)
- HTTPS / HTTP indicator in the address bar
- Shortcuts: `Ctrl+T` new tab, `Ctrl+W` close, `Ctrl+Tab` / `Ctrl+Shift+Tab` next/previous tab, `Ctrl+L` / `F6` address bar, `Alt+←` / `Alt+→`, `Alt+Home` home, middle-click a tab to close it
- Developer tools (F12) disabled by default
- A tab whose renderer process crashes is reloaded automatically
- WebView2 password autosave enabled

### Shared-workstation security
- **Automatic sign-out after inactivity** (`IdleTimeoutMinutes`), with a warning banner 60 s before
- **Single instance per Windows session**
- Windows / Microsoft account SSO disabled in WebView2 (the shared Windows account's credentials are never sent to websites)

### Operations
- Daily **technical log** `hub-YYYY-MM-DD.log` (errors, crashes, blocked navigation…)
- Global exception handler: unexpected errors are logged without closing the app
- **Configuration validated at startup**: explicit message when the file is missing or invalid
- Configuration can be centralized in `%ProgramData%\Hub\hub.config.json` (takes precedence, never overwritten by updates)
- Automatic purge of old logs (`LogRetentionMonths`)

### UI
- Automatic French / English translation based on system language
- Clean, compact design (two bars: tabs + navigation)
- User avatar + sign-out button in the main bar
- Version shown on the login screen

---

## Tech stack

| Component | Detail |
|---|---|
| Framework | .NET 8, WPF |
| Embedded browser | Microsoft WebView2 |
| Authentication | Active Directory - `System.DirectoryServices.AccountManagement` |
| Network check | TCP 389 + LDAP bind |
| Configuration | JSON (`hub.config.json`, comments allowed) |
| Tests | xUnit (`tests/Hub.Tests`) |
| CI | GitHub Actions (`.github/workflows/build.yml`): tests + installer |
| Deployment | Inno Setup, requires the .NET 8 Desktop runtime and WebView2 |

---

## Configuration (`hub.config.json`)

Files are looked up in this order:
1. `%ProgramData%\Hub\hub.config.json` — recommended in production (GPO / SCCM), never touched by the installer
2. `hub.config.json` next to `Hub.exe` — installed once, **kept across updates**

```json
{
  "AppTitle": "Company",
  "Domain": "company.lan",
  "CacheFolder": null,
  "FirstConnectionUrl": "https://intranet.company.lan/first-connection",

  "IdleTimeoutMinutes": 15,
  "MaxLoginAttempts": 5,
  "LockoutSeconds": 30,
  "AllowedHosts": [ "*.company.lan" ],
  "EnableDevTools": false,
  "AuditLogFolder": "\\\\fileserver\\HubAudit$",
  "LogRetentionMonths": 12,

  "Apps": [
    { "Name": "Intranet", "Url": "https://intranet.company.lan/", "OpenOnStartup": true },
    { "Name": "Mail", "Url": "https://mail.company.lan/" }
  ]
}
```

| Field | Default | Description |
|---|---|---|
| `AppTitle` | `Hub` | Shown in the title bar, on the login screen and on the home page |
| `Domain` | — | **Required.** AD domain used for authentication |
| `CacheFolder` | `null` | Root folder for the WebView2 cache (environment variables allowed). `null` = `%LocalAppData%\Hub\Cache\` |
| `FirstConnectionUrl` | `null` | URL opened by the "First connection" link. `null` hides the link |
| `IdleTimeoutMinutes` | `0` | Automatic sign-out after N minutes without keyboard/mouse input. `0` = disabled |
| `MaxLoginAttempts` | `5` | Consecutive failures before a temporary lock. `0` = disabled |
| `LockoutSeconds` | `30` | Lock duration |
| `AllowedHosts` | `[]` | Allowed hosts (`host.example` or `*.example` for domain + subdomains). Empty = no restriction. Favorite hosts are added automatically. **Remember identity provider hosts** (ADFS, `login.microsoftonline.com`…) used in top-level navigation |
| `EnableDevTools` | `false` | Enables F12 / developer tools |
| `AuditLogFolder` | `null` | Folder (UNC allowed) where the audit log is copied, one file per computer and month. Users need write access |
| `LogRetentionMonths` | `12` | Purge local logs older than this. `0` = never |
| `Apps[].Name` | — | Favorite label and default tab title |
| `Apps[].Url` | — | http(s) URL loaded when opened (invalid favorites are skipped and logged) |
| `Apps[].OpenOnStartup` | `false` | Opens this favorite in a tab on launch |

**Startup behavior:**
- If **no** favorite has `OpenOnStartup: true` → a single "Home" tab opens
- If **at least one** favorite has `OpenOnStartup: true` → only those favorites are opened (first one active)

---

## Logs (`%LocalAppData%\Hub\Logs\`)

### Audit: `connexions-YYYY-MM.csv`

```
Date;Heure;Evenement;Login;Poste
2026-06-10;08:30:00;AJOUT_UTILISATEUR;jdupont;PC-RECEPTION-01
2026-06-10;08:32:14;CONNEXION_OK;jdupont;PC-RECEPTION-01
2026-06-10;08:45:01;CONNEXION_ECHEC;jmartin;PC-RECEPTION-01
2026-06-10;09:12:33;DECONNEXION;jdupont;PC-RECEPTION-01
```

| Event | Meaning |
|---|---|
| `CONNEXION_OK` | Successful authentication |
| `CONNEXION_ECHEC` | Invalid credentials |
| `CONNEXION_BLOQUEE` | Form locked after `MaxLoginAttempts` failures |
| `DECONNEXION` | User clicked Sign out |
| `DECONNEXION_INACTIVITE` | Automatic sign-out after `IdleTimeoutMinutes` |
| `FERMETURE` | Window closed without signing out |
| `AJOUT_UTILISATEUR` | New account saved after first successful login |
| `SUPPRESSION_UTILISATEUR` | Profile removed via the ✕ button on the login screen |

Fields are sanitized against formula injection (Excel).
> Files created before version 1.1 have no `Poste` (computer) column.

### Technical: `hub-YYYY-MM-DD.log`

Startup, WebView2 runtime version, authentication errors, blocked navigation, process crashes, unhandled exceptions.

---

## Installation

### Build the installer

Requirements: .NET 8 SDK, Inno Setup 6.

```powershell
.\installer\Build-Installer.ps1
```

The script runs the tests, publishes the app to `artifacts\publish`, then produces `installer\Output\Hub-Setup-<version>.exe`.
The version is read from `Hub.csproj` (`<Version>`): that is the only place to change it.

The GitHub Actions CI produces the same installer as an artifact on every push.

### What the setup does
- Checks for the .NET 8 Desktop runtime and the WebView2 runtime (warning + link if missing)
- Installs the app to `%ProgramFiles%\Hub\`
- Installs `hub.config.json` **only if it does not exist** (updates keep your configuration)
- Creates `%ProgramData%\Hub\`
- Refuses to update while Hub is running
- Creates a public desktop shortcut

### Silent deployment (GPO / SCCM / Intune)

```powershell
Hub-Setup-1.1.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="C:\Windows\Temp\hub-setup.log"
```

In silent mode no dialog is shown: missing prerequisites are only logged.
Then deploy the configuration to `%ProgramData%\Hub\hub.config.json`.

### Go-live checklist
- [ ] `Domain` set and domain controllers reachable on TCP 389 from the workstations
- [ ] `IdleTimeoutMinutes` set (e.g. 10-15 min)
- [ ] `AllowedHosts` set if workstations must only reach internal apps
- [ ] `AuditLogFolder` on a share users can write to (read restricted to admins)
- [ ] .NET 8 Desktop Runtime and WebView2 Runtime deployed
- [ ] Test: sign in, sign out, idle timeout, profile removal, `target="_blank"` link

### Known limitations
- Each user's cache lives in the shared Windows account profile: a user with File Explorer access could technically read another SID's folder. For strong isolation, restrict access to `%LocalAppData%\Hub\Cache` (AppLocker, Explorer restriction GPO) or use distinct Windows accounts.
- Brute-force throttling is local to the workstation; the AD lockout policy remains the main protection.

---

## Development

```bash
dotnet build Hub.sln
dotnet test tests/Hub.Tests
```

The project also compiles outside Windows (`EnableWindowsTargeting`) but only runs on Windows.

---

## Translations

UI strings are stored in `Resources/Strings.{lang}.resx`.
The language is auto-detected at startup (any language with a resx file, English fallback for missing keys).
To add a language, create `Resources/Strings.es.resx` and include it in the project.
