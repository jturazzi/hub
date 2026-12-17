using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Hub.Services;
using Microsoft.Web.WebView2.Core;

namespace Hub;

public partial class App : Application
{
    // "Local\" : une instance par session Windows (compatible RDS / changement rapide d'utilisateur).
    // Le même nom est déclaré dans AppMutex de l'installateur pour bloquer une mise à jour pendant l'exécution.
    private const string MutexName = @"Local\Hub-SingleInstance";
    private Mutex? _instanceMutex;

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        AppLog.Initialize();
        RegisterGlobalExceptionHandlers();

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            Trace("Instance déjà en cours : arrêt.");
            MessageBox.Show(L10n.T("App_AlreadyRunning"), "Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        var config = HubConfigService.Load();
        AppLog.Purge(config.LogRetentionMonths);
        ConnectionLogService.Configure(config.AuditLogFolder);

        if (HubConfigService.Errors.Count > 0)
        {
            var details = string.Join(Environment.NewLine, HubConfigService.Errors.Select(err => "• " + err));
            Trace($"Configuration invalide : {details}");
            MessageBox.Show(L10n.T("App_ConfigError", details), config.AppTitle,
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        // Vérifie la présence du runtime WebView2 avant même l'écran de connexion
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            Trace($"Runtime WebView2 : {version}");
        }
        catch (Exception ex)
        {
            Trace($"Runtime WebView2 absent : {ex.Message}");
            MessageBox.Show(L10n.T("Msg_WebView2Missing", ex.Message), L10n.T("Msg_Error"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(3);
            return;
        }

        while (true)
        {
            var loginWindow = new LoginWindow();
            if (loginWindow.ShowDialog() != true || loginWindow.AuthenticatedUser is null)
            {
                Shutdown();
                return;
            }

            var mainWindow = new MainWindow(loginWindow.AuthenticatedUser);
            MainWindow = mainWindow;
            mainWindow.ShowDialog();

            // Déconnexion (manuelle ou inactivité) → retour à l'écran de connexion ; fermeture → sortie
            if (!mainWindow.RequestedLogout)
            {
                Shutdown();
                return;
            }
        }
    }

    private void Application_Exit(object sender, ExitEventArgs e)
    {
        Trace($"=== Arrêt (code {e.ApplicationExitCode}) ===");
        try { _instanceMutex?.ReleaseMutex(); } catch { /* déjà libéré */ }
        _instanceMutex?.Dispose();
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppLog.Error("Exception non gérée (AppDomain)", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Tâche non observée", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Exception non gérée (UI)", e.Exception);

        // L'application reste ouverte : un poste partagé ne doit pas « planter » devant l'utilisateur.
        e.Handled = true;
        try
        {
            MessageBox.Show(
                L10n.T("App_UnhandledError", e.Exception.Message, ConnectionLogService.LogDirectory),
                L10n.T("Msg_Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { /* affichage impossible : déjà journalisé */ }
    }

    private static void Trace(string message) => System.Diagnostics.Trace.WriteLine(message);
}
