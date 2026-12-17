using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Hub.Services;

/// <summary>
/// Journal d'audit CSV mensuel (local + copie optionnelle vers un dossier central / partage réseau).
/// </summary>
public static class ConnectionLogService
{
    private static readonly object Sync = new();

    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Hub", "Logs");

    private static string? _centralFolder;

    private const string Header = "Date;Heure;Evenement;Login;Poste";

    public static string LogDirectory => LogDir;

    /// <summary>Active la duplication du journal vers un dossier central (UNC possible).</summary>
    public static void Configure(string? centralFolder) => _centralFolder = centralFolder;

    public static void LogLoginSuccess(string samAccountName) => Append("CONNEXION_OK", samAccountName);
    public static void LogLoginFailed(string samAccountName)  => Append("CONNEXION_ECHEC", samAccountName);
    public static void LogLoginLocked(string samAccountName)  => Append("CONNEXION_BLOQUEE", samAccountName);
    public static void LogLogout(string samAccountName)       => Append("DECONNEXION", samAccountName);
    public static void LogIdleLogout(string samAccountName)   => Append("DECONNEXION_INACTIVITE", samAccountName);
    public static void LogWindowClosed(string samAccountName) => Append("FERMETURE", samAccountName);
    public static void LogUserAdded(string samAccountName)    => Append("AJOUT_UTILISATEUR", samAccountName);
    public static void LogUserRemoved(string samAccountName)  => Append("SUPPRESSION_UTILISATEUR", samAccountName);

    private static void Append(string evenement, string login)
    {
        var now  = DateTime.Now;
        var line = string.Join(';',
            now.ToString("yyyy-MM-dd"),
            now.ToString("HH:mm:ss"),
            evenement,
            SanitizeCsvField(login),
            SanitizeCsvField(Environment.MachineName));

        lock (Sync)
        {
            // Local : fichier par mois
            WriteLine(Path.Combine(LogDir, $"connexions-{now:yyyy-MM}.csv"), line);

            // Central : fichier par poste et par mois (évite les conflits d'écriture entre postes)
            if (!string.IsNullOrWhiteSpace(_centralFolder))
            {
                var file = Path.Combine(_centralFolder,
                    $"connexions-{now:yyyy-MM}-{SanitizeFileName(Environment.MachineName)}.csv");
                WriteLine(file, line);
            }
        }
    }

    private static void WriteLine(string file, string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var sb = new StringBuilder();
            if (!File.Exists(file)) sb.Append(Header).Append(Environment.NewLine);
            sb.Append(line).Append(Environment.NewLine);
            File.AppendAllText(file, sb.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            // Non bloquant : l'audit ne doit jamais empêcher la connexion
            Trace.WriteLine($"[audit] écriture impossible dans {file} : {ex.Message}");
        }
    }

    /// <summary>
    /// Neutralise un champ CSV : supprime séparateurs / retours à la ligne et
    /// empêche l'injection de formules Excel (=, +, -, @ en tête).
    /// </summary>
    public static string SanitizeCsvField(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is ';' or '"' or ',') sb.Append('_');
            else if (char.IsControl(c)) continue;
            else sb.Append(c);
        }

        var s = sb.ToString().Trim();
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t')
            s = "'" + s;

        return s.Length > 128 ? s[..128] : s;
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (var c in value) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        return sb.ToString();
    }
}
