using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Hub.Models;

namespace Hub.Services;

/// <summary>
/// Charge la configuration une seule fois par processus.
/// Ordre de recherche :
///   1. %ProgramData%\Hub\hub.config.json  (déploiement GPO / SCCM, non écrasé par les mises à jour)
///   2. hub.config.json à côté de l'exécutable
/// </summary>
public static class HubConfigService
{
    private static readonly object Sync = new();
    private static HubConfig? _cached;

    public static string ProgramDataConfigPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Hub", "hub.config.json");

    public static string AppDirConfigPath { get; } = Path.Combine(AppContext.BaseDirectory, "hub.config.json");

    /// <summary>Chemin du fichier effectivement chargé (null = valeurs par défaut).</summary>
    public static string? LoadedFrom { get; private set; }

    /// <summary>Erreurs bloquantes de configuration (fichier illisible, JSON invalide, domaine vide…).</summary>
    public static IReadOnlyList<string> Errors { get; private set; } = [];

    /// <summary>Avertissements non bloquants (favori ignoré, valeur corrigée…).</summary>
    public static IReadOnlyList<string> Warnings { get; private set; } = [];

    public static HubConfig Load()
    {
        lock (Sync)
        {
            return _cached ??= LoadCore();
        }
    }

    private static HubConfig LoadCore()
    {
        var path = File.Exists(ProgramDataConfigPath) ? ProgramDataConfigPath
                 : File.Exists(AppDirConfigPath)      ? AppDirConfigPath
                 : null;

        if (path is null)
        {
            Errors = [$"Aucun fichier de configuration trouvé ({ProgramDataConfigPath} ou {AppDirConfigPath})."];
            return Default();
        }

        try
        {
            var json   = File.ReadAllText(path);
            var config = Parse(json, out var errors, out var warnings);
            LoadedFrom = path;
            Errors     = errors;
            Warnings   = warnings;

            foreach (var w in warnings) Trace.WriteLine($"[config] {w}");
            Trace.WriteLine($"[config] chargée depuis {path}");
            return config;
        }
        catch (Exception ex)
        {
            Errors = [$"{path} : {ex.Message}"];
            return Default();
        }
    }

    /// <summary>Désérialise et valide une configuration JSON (exposé pour les tests).</summary>
    public static HubConfig Parse(string json, out List<string> errors, out List<string> warnings)
    {
        errors   = [];
        warnings = [];

        HubConfig? raw;
        try
        {
            raw = JsonSerializer.Deserialize<HubConfig>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling         = JsonCommentHandling.Skip,
                AllowTrailingCommas         = true
            });
        }
        catch (JsonException ex)
        {
            errors.Add($"JSON invalide (ligne {ex.LineNumber + 1}) : {ex.Message}");
            return Default();
        }

        if (raw is null)
        {
            errors.Add("Configuration vide.");
            return Default();
        }

        if (string.IsNullOrWhiteSpace(raw.Domain))
            errors.Add("Le champ « Domain » est obligatoire.");

        var apps = new List<AppEntry>();
        foreach (var app in raw.Apps ?? [])
        {
            if (string.IsNullOrWhiteSpace(app.Name))
            {
                warnings.Add($"Favori sans nom ignoré ({app.Url}).");
                continue;
            }
            if (!UrlPolicy.IsWebUrl(app.Url))
            {
                warnings.Add($"Favori « {app.Name} » ignoré : URL invalide ({app.Url}).");
                continue;
            }
            apps.Add(app);
        }

        var allowed = (raw.AllowedHosts ?? []).Where(h => !string.IsNullOrWhiteSpace(h))
                                              .Select(h => h.Trim().ToLowerInvariant())
                                              .ToList();

        // Les hôtes des favoris et de la page "Première connexion" sont toujours autorisés.
        if (allowed.Count > 0)
        {
            foreach (var app in apps)
                if (Uri.TryCreate(app.Url, UriKind.Absolute, out var u)) allowed.Add(u.Host.ToLowerInvariant());
            allowed = allowed.Distinct().ToList();
        }

        if (raw.FirstConnectionUrl is { Length: > 0 } fcu && !UrlPolicy.IsWebUrl(fcu))
            warnings.Add($"FirstConnectionUrl invalide ignorée ({fcu}).");

        return new HubConfig
        {
            AppTitle           = string.IsNullOrWhiteSpace(raw.AppTitle) ? "Hub" : raw.AppTitle.Trim(),
            Domain             = raw.Domain?.Trim() ?? "",
            CacheFolder        = string.IsNullOrWhiteSpace(raw.CacheFolder)
                                    ? null : Environment.ExpandEnvironmentVariables(raw.CacheFolder),
            FirstConnectionUrl = UrlPolicy.IsWebUrl(raw.FirstConnectionUrl) ? raw.FirstConnectionUrl : null,
            Apps               = apps,
            IdleTimeoutMinutes = Math.Max(0, raw.IdleTimeoutMinutes),
            MaxLoginAttempts   = Math.Max(0, raw.MaxLoginAttempts),
            LockoutSeconds     = Math.Clamp(raw.LockoutSeconds, 1, 3600),
            AllowedHosts       = allowed,
            EnableDevTools     = raw.EnableDevTools,
            AuditLogFolder     = string.IsNullOrWhiteSpace(raw.AuditLogFolder)
                                    ? null : Environment.ExpandEnvironmentVariables(raw.AuditLogFolder),
            LogRetentionMonths = Math.Max(0, raw.LogRetentionMonths)
        };
    }

    private static HubConfig Default() => new()
    {
        AppTitle = "Hub",
        Domain   = ""
    };
}
