using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Hub.Services;

/// <summary>
/// Règles d'URL : validation, normalisation de la barre d'adresse, liste blanche d'hôtes.
/// Aucune dépendance WPF/WebView2 (testable).
/// </summary>
public static class UrlPolicy
{
    public static bool IsWebUrl([NotNullWhen(true)] string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrEmpty(u.Host);

    /// <summary>
    /// Convertit la saisie de la barre d'adresse en URL http(s). Retourne null si la saisie
    /// n'est pas une adresse exploitable (espaces, schéma interdit…).
    /// </summary>
    public static Uri? NormalizeAddressInput(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();

        if (text.Contains(' ')) return null;

        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return null;
        if (string.IsNullOrEmpty(uri.Host)) return null;
        return uri;
    }

    /// <summary>
    /// Vrai si l'URL est autorisée par la liste blanche. Liste vide = tout autorisé.
    /// Motifs acceptés : "intranet.company.lan" (exact) ou "*.company.lan" (domaine + sous-domaines).
    /// Les schémas non web (about:, data:, blob:) sont toujours autorisés : ils ne sortent pas du poste.
    /// </summary>
    public static bool IsAllowed(string? url, IReadOnlyCollection<string> allowedHosts)
    {
        if (allowedHosts.Count == 0) return true;
        if (string.IsNullOrEmpty(url)) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        if (uri.Scheme is "about" or "data" or "blob") return true;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;

        var host = uri.Host.ToLowerInvariant();
        foreach (var pattern in allowedHosts)
        {
            var p = pattern.Trim().ToLowerInvariant();
            if (p.Length == 0) continue;

            if (p.StartsWith("*.", StringComparison.Ordinal))
            {
                var root = p[2..];
                if (host == root || host.EndsWith("." + root, StringComparison.Ordinal)) return true;
            }
            else if (host == p)
            {
                return true;
            }
        }
        return false;
    }
}
