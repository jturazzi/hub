using System.Collections.Generic;

namespace Hub.Models;

public sealed class HubConfig
{
    public string AppTitle            { get; init; } = "Hub";
    public string Domain              { get; init; } = "";
    public string? CacheFolder        { get; init; }
    public string? FirstConnectionUrl { get; init; }
    public List<AppEntry> Apps        { get; init; } = [];

    /// <summary>Déconnexion automatique après N minutes sans activité clavier/souris. 0 = désactivé.</summary>
    public int IdleTimeoutMinutes     { get; init; }

    /// <summary>Nombre d'échecs consécutifs avant blocage temporaire du formulaire de connexion. 0 = désactivé.</summary>
    public int MaxLoginAttempts       { get; init; } = 5;

    /// <summary>Durée du blocage (secondes) après <see cref="MaxLoginAttempts"/> échecs.</summary>
    public int LockoutSeconds         { get; init; } = 30;

    /// <summary>
    /// Hôtes autorisés pour la navigation (ex : "intranet.company.lan", "*.company.lan").
    /// Liste vide ou absente = aucune restriction.
    /// </summary>
    public List<string> AllowedHosts  { get; init; } = [];

    /// <summary>Autorise les outils de développement (F12). Désactivé par défaut en production.</summary>
    public bool EnableDevTools        { get; init; }

    /// <summary>Dossier (UNC possible) où dupliquer le journal d'audit CSV. null = local uniquement.</summary>
    public string? AuditLogFolder     { get; init; }

    /// <summary>Durée de conservation des journaux locaux (mois). 0 = illimité.</summary>
    public int LogRetentionMonths     { get; init; } = 12;
}

public sealed class AppEntry
{
    public string Name           { get; init; } = "";
    public string Url            { get; init; } = "";
    public bool   OpenOnStartup  { get; init; }
}
