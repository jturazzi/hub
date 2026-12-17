# Hub

Portail bureautique Windows donnant accès aux applications web internes, conçu pour les postes à **session Windows partagée**.

---

## Problématique

Sur un poste partagé, plusieurs utilisateurs tournent sous le **même compte Windows**. Un navigateur classique (Chrome, Edge…) ne cloisonne pas les sessions : l'utilisateur suivant hérite des cookies, de la messagerie ouverte et des mots de passe enregistrés du précédent.

Hub résout ce problème :

- **Authentification AD obligatoire** à chaque lancement, avec test préalable de joignabilité du contrôleur de domaine (port LDAP 389 + bind LDAP)
- **Cache WebView2 isolé par SID** : chaque utilisateur AD possède son propre profil de navigation dans `%LocalAppData%\Hub\Cache\{SID}\`
- **Déconnexion explicite ou automatique (inactivité)** : ferme toutes les sessions web actives
- **Traçabilité** : chaque connexion, déconnexion, ajout et suppression de profil est enregistré dans un CSV mensuel (local + partage central optionnel)

---

## Fonctionnalités

### Authentification
- Authentification LDAP / Active Directory (Kerberos/NTLM signé et chiffré)
- **Test de joignabilité AD** avant la tentative (TCP 389 + bind LDAP, sans ping ICMP souvent filtré) : message clair si le serveur est inaccessible plutôt qu'un faux « identifiants invalides »
- **Anti force brute local** : blocage temporaire du formulaire après N échecs (`MaxLoginAttempts`, `LockoutSeconds`)
- Mémorisation des comptes précédemment connectés (fichier chiffré DPAPI, écriture atomique)
- Sélection rapide via une liste déroulante
- Lien **« Première connexion »** configurable
- Suppression d'un profil : efface également le cache WebView2 associé

### Navigateur intégré
- **Multi-onglets** indépendants : chaque onglet possède sa propre instance WebView2 et son historique
- **Liens `target="_blank"` / `window.open`** ouverts dans un nouvel onglet Hub (même profil cloisonné, `window.opener` conservé pour les SSO / OAuth)
- **Liste blanche d'hôtes** optionnelle (`AllowedHosts`) : toute autre adresse est bloquée avec une page explicite
- **Page d'accueil interne** avec grille de cartes des favoris
- **Ouverture automatique au démarrage** des favoris marqués `OpenOnStartup` (préchargement en arrière-plan)
- Indicateur HTTPS / HTTP dans la barre d'adresse
- Raccourcis : `Ctrl+T` nouvel onglet, `Ctrl+W` fermer, `Ctrl+Tab` / `Ctrl+Maj+Tab` onglet suivant/précédent, `Ctrl+L` / `F6` barre d'adresse, `Alt+←` / `Alt+→`, `Alt+Début` accueil, clic molette sur un onglet pour le fermer
- Outils de développement (F12) désactivés par défaut
- Rechargement automatique d'un onglet dont le processus de rendu plante
- Sauvegarde automatique des mots de passe WebView2

### Sécurité poste partagé
- **Déconnexion automatique après inactivité** (`IdleTimeoutMinutes`), avec bandeau d'avertissement 60 s avant
- **Une seule instance par session Windows**
- SSO Windows / compte Microsoft de la session désactivé dans WebView2 (les identifiants du compte Windows partagé ne sont jamais transmis aux sites)

### Exploitation
- **Journal technique** quotidien `hub-AAAA-MM-JJ.log` (erreurs, plantages, navigation bloquée…)
- Gestionnaire global d'exceptions : une erreur inattendue est journalisée sans fermer l'application
- **Configuration validée au démarrage** : message explicite si le fichier est absent ou invalide
- Configuration centralisable dans `%ProgramData%\Hub\hub.config.json` (prioritaire, jamais écrasée par une mise à jour)
- Purge automatique des journaux anciens (`LogRetentionMonths`)

### Interface
- Traduction automatique français / anglais selon la langue système
- Design clair et compact (deux barres : onglets + navigation)
- Avatar utilisateur + bouton déconnexion dans la barre principale
- Version affichée sur l'écran de connexion

---

## Stack technique

| Composant | Détail |
|---|---|
| Framework | .NET 8, WPF |
| Navigateur embarqué | Microsoft WebView2 |
| Authentification | Active Directory - `System.DirectoryServices.AccountManagement` |
| Test réseau | TCP 389 + bind LDAP |
| Configuration | JSON (`hub.config.json`, commentaires autorisés) |
| Tests | xUnit (`tests/Hub.Tests`) |
| CI | GitHub Actions (`.github/workflows/build.yml`) : tests + installateur |
| Déploiement | Inno Setup, nécessite le runtime .NET 8 Desktop et WebView2 |

---

## Structure du projet

```
Hub/
- .github/workflows/build.yml  # CI : tests + génération de l'installateur
- installer/
  - Build-Installer.ps1        # tests → publish → Inno Setup
  - Hub.iss
- Models/
  - AuthenticatedUser.cs
  - HubConfig.cs
  - SavedUser.cs
- Resources/
  - Strings.fr.resx
  - Strings.en.resx
- Services/
  - AppLog.cs                  # journal technique + purge
  - ConnectionLogService.cs    # audit CSV (local + central), protection injection CSV
  - HubConfigService.cs        # chargement + validation de la configuration
  - IdleMonitor.cs             # détection d'inactivité (GetLastInputInfo)
  - L10n.cs
  - LdapAuthService.cs         # IsReachable() + Authenticate()
  - UrlPolicy.cs               # validation d'URL, barre d'adresse, liste blanche
  - UserHistoryService.cs      # DPAPI
  - WebViewHostManager.cs      # environnement WebView2 par SID
- tests/Hub.Tests/             # tests unitaires (logique sans interface)
- LoginWindow.xaml(.cs)
- MainWindow.xaml(.cs)
- hub.config.json
- App.xaml(.cs)                # instance unique, exceptions globales, contrôles au démarrage
```

---

## Configuration (`hub.config.json`)

Fichiers recherchés, dans l'ordre :
1. `%ProgramData%\Hub\hub.config.json` — recommandé en production (GPO / SCCM), jamais modifié par l'installateur
2. `hub.config.json` à côté de `Hub.exe` — installé une seule fois, **conservé lors des mises à jour**

```json
{
  "AppTitle": "Company",
  "Domain": "company.lan",
  "CacheFolder": null,
  "FirstConnectionUrl": "https://intranet.company.lan/premiere-connexion",

  "IdleTimeoutMinutes": 15,
  "MaxLoginAttempts": 5,
  "LockoutSeconds": 30,
  "AllowedHosts": [ "*.company.lan" ],
  "EnableDevTools": false,
  "AuditLogFolder": "\\\\srv-fichiers\\HubAudit$",
  "LogRetentionMonths": 12,

  "Apps": [
    { "Name": "Intranet", "Url": "https://intranet.company.lan/", "OpenOnStartup": true },
    { "Name": "Messagerie", "Url": "https://mail.company.lan/" }
  ]
}
```

| Champ | Défaut | Description |
|---|---|---|
| `AppTitle` | `Hub` | Nom affiché dans la barre de titre, l'écran de connexion et la page d'accueil |
| `Domain` | — | **Obligatoire.** Domaine AD utilisé pour l'authentification |
| `CacheFolder` | `null` | Dossier racine du cache WebView2 (variables d'environnement acceptées). `null` = `%LocalAppData%\Hub\Cache\` |
| `FirstConnectionUrl` | `null` | URL ouverte par le lien « Première connexion ». `null` masque le lien |
| `IdleTimeoutMinutes` | `0` | Déconnexion automatique après N minutes sans clavier/souris. `0` = désactivé |
| `MaxLoginAttempts` | `5` | Échecs consécutifs avant blocage temporaire. `0` = désactivé |
| `LockoutSeconds` | `30` | Durée du blocage |
| `AllowedHosts` | `[]` | Hôtes autorisés (`hote.exemple` ou `*.exemple` pour domaine + sous-domaines). Vide = pas de restriction. Les hôtes des favoris sont ajoutés automatiquement. **Penser aux hôtes d'authentification** (ADFS, `login.microsoftonline.com`…) et aux CDN utilisés en navigation principale |
| `EnableDevTools` | `false` | Active F12 / outils de développement |
| `AuditLogFolder` | `null` | Dossier (UNC possible) où dupliquer l'audit, un fichier par poste et par mois. Les utilisateurs doivent pouvoir y écrire |
| `LogRetentionMonths` | `12` | Purge des journaux locaux plus anciens. `0` = jamais |
| `Apps[].Name` | — | Libellé du favori et titre par défaut de l'onglet |
| `Apps[].Url` | — | URL http(s) chargée à l'ouverture (un favori invalide est ignoré et journalisé) |
| `Apps[].OpenOnStartup` | `false` | Ouvre ce favori dans un onglet au lancement |

**Comportement au démarrage :**
- Si **aucun** favori n'a `OpenOnStartup: true` → un seul onglet « Accueil » s'ouvre
- Si **au moins un** favori a `OpenOnStartup: true` → seuls ces favoris sont ouverts (le 1er actif)

---

## Journaux (`%LocalAppData%\Hub\Logs\`)

### Audit : `connexions-AAAA-MM.csv`

```
Date;Heure;Evenement;Login;Poste
2026-06-10;08:30:00;AJOUT_UTILISATEUR;jdupont;PC-ACCUEIL-01
2026-06-10;08:32:14;CONNEXION_OK;jdupont;PC-ACCUEIL-01
2026-06-10;08:45:01;CONNEXION_ECHEC;jmartin;PC-ACCUEIL-01
2026-06-10;09:12:33;DECONNEXION;jdupont;PC-ACCUEIL-01
```

| Événement | Signification |
|---|---|
| `CONNEXION_OK` | Authentification réussie |
| `CONNEXION_ECHEC` | Identifiants invalides |
| `CONNEXION_BLOQUEE` | Formulaire bloqué après `MaxLoginAttempts` échecs |
| `DECONNEXION` | Clic sur le bouton Déconnexion |
| `DECONNEXION_INACTIVITE` | Déconnexion automatique après `IdleTimeoutMinutes` |
| `FERMETURE` | Fenêtre fermée sans déconnexion |
| `AJOUT_UTILISATEUR` | Nouveau compte mémorisé après 1re connexion réussie |
| `SUPPRESSION_UTILISATEUR` | Profil supprimé via le bouton ✕ de l'écran de connexion |

Les champs sont neutralisés contre l'injection de formules (Excel).
> Les fichiers créés avant la version 1.1 n'ont pas la colonne `Poste`.

### Technique : `hub-AAAA-MM-JJ.log`

Démarrage, version du runtime WebView2, erreurs d'authentification, navigations bloquées, plantages de processus, exceptions non gérées.

---

## Installation

### Générer l'installateur

Prérequis : .NET 8 SDK, Inno Setup 6.

```powershell
.\installer\Build-Installer.ps1
```

Le script exécute les tests, publie l'application dans `artifacts\publish`, puis produit `installer\Output\Hub-Setup-<version>.exe`.
La version est lue dans `Hub.csproj` (`<Version>`) : c'est le seul endroit à modifier.

La CI GitHub Actions produit le même installateur comme artefact à chaque push.

### Ce que fait le setup
- Vérifie la présence du runtime .NET 8 Desktop et du runtime WebView2 (avertissement + lien si absent)
- Installe l'application dans `%ProgramFiles%\Hub\`
- Installe `hub.config.json` **uniquement s'il n'existe pas** (mise à jour sans perte de configuration)
- Crée `%ProgramData%\Hub\`
- Refuse de mettre à jour pendant que Hub est ouvert
- Crée un raccourci sur le bureau public

### Déploiement silencieux (GPO / SCCM / Intune)

```powershell
Hub-Setup-1.1.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="C:\Windows\Temp\hub-setup.log"
```

En mode silencieux, aucune boîte de dialogue : les prérequis manquants sont seulement journalisés.
Déployer ensuite la configuration dans `%ProgramData%\Hub\hub.config.json`.

### Checklist de mise en production
- [ ] `Domain` renseigné et contrôleurs joignables en TCP 389 depuis les postes
- [ ] `IdleTimeoutMinutes` défini (ex. 10-15 min)
- [ ] `AllowedHosts` défini si les postes ne doivent accéder qu'aux applications internes
- [ ] `AuditLogFolder` sur un partage accessible en écriture aux utilisateurs (lecture réservée aux administrateurs)
- [ ] .NET 8 Desktop Runtime et WebView2 Runtime déployés sur les postes
- [ ] Test : connexion, déconnexion, inactivité, suppression de profil, lien `target="_blank"`

### Limites connues
- Le cache de chaque utilisateur est stocké dans le profil du compte Windows partagé : un utilisateur ayant accès à l'explorateur de fichiers peut techniquement lire le dossier d'un autre SID. Pour un cloisonnement fort, restreindre l'accès à `%LocalAppData%\Hub\Cache` (AppLocker, GPO de restriction de l'explorateur) ou utiliser des comptes Windows distincts.
- Le blocage anti force brute est local au poste ; la politique de verrouillage AD reste la protection principale.

---

## Développement

```bash
dotnet build Hub.sln
dotnet test tests/Hub.Tests
```

Le projet compile aussi hors Windows (`EnableWindowsTargeting`), mais ne s'exécute que sous Windows.

---

## Traduction

Les textes de l'interface sont dans `Resources/Strings.{lang}.resx`.
La langue est détectée automatiquement au démarrage (toute langue disposant d'un fichier resx, repli sur l'anglais pour les clés manquantes).
Pour ajouter une langue, créer `Resources/Strings.es.resx` et l'inclure dans le projet.
