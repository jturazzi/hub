using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Hub.Services;

/// <summary>
/// Journal technique : redirige Trace.WriteLine vers %LocalAppData%\Hub\Logs\hub-AAAA-MM-JJ.log
/// et purge les anciens journaux selon la rétention configurée.
/// </summary>
public static class AppLog
{
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            Directory.CreateDirectory(ConnectionLogService.LogDirectory);
            var file = Path.Combine(ConnectionLogService.LogDirectory, $"hub-{DateTime.Now:yyyy-MM-dd}.log");
            Trace.Listeners.Add(new TimestampedFileListener(file));
            Trace.AutoFlush = true;
            Trace.WriteLine($"=== Hub {Version} démarré sur {Environment.MachineName} ({Environment.OSVersion}) ===");
        }
        catch
        {
            // Pas de journal technique : l'application reste utilisable
        }
    }

    public static string Version =>
        typeof(AppLog).Assembly.GetName().Version?.ToString(3) ?? "?";

    public static void Error(string context, Exception ex) =>
        Trace.WriteLine($"[ERREUR] {context} : {ex}");

    /// <summary>Supprime les journaux (*.log, *.csv) plus anciens que <paramref name="months"/> mois.</summary>
    public static void Purge(int months)
    {
        if (months <= 0) return;
        try
        {
            var dir = new DirectoryInfo(ConnectionLogService.LogDirectory);
            if (!dir.Exists) return;

            var limit = DateTime.Now.AddMonths(-months);
            foreach (var f in dir.EnumerateFiles().Where(f => f.Extension is ".log" or ".csv"))
            {
                if (f.LastWriteTime < limit)
                {
                    try { f.Delete(); } catch { /* fichier verrouillé : prochaine fois */ }
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Purge des journaux impossible : {ex.Message}");
        }
    }

    private sealed class TimestampedFileListener(string path) : TextWriterTraceListener(
        new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true })
    {
        public override void WriteLine(string? message) =>
            base.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}");
    }
}
