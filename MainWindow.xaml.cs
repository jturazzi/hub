using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Hub.Models;
using Hub.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Hub;

public partial class MainWindow : Window
{
    private static readonly TimeSpan IdleWarningDelay = TimeSpan.FromSeconds(60);

    private readonly AuthenticatedUser  _authenticatedUser;
    private readonly WebViewHostManager _webViewManager;
    private readonly HubConfig          _config;
    private readonly IdleMonitor?       _idleMonitor;

    private readonly List<BrowserTab> _tabs = new();
    private BrowserTab? _activeTab;
    private bool _isDisposing;
    private bool _idleLogout;
    private bool _browserCrashHandled;
    private int  _tabCounter;

    public bool RequestedLogout { get; private set; }

    private sealed class BrowserTab
    {
        public string   Key       { get; init; } = "";
        public string   Title     { get; set; }  = "";
        public bool     IsHome    { get; set; }
        public bool     IsLoading { get; set; }
        public WebView2? WebView  { get; set; }
        public CoreWebView2? Core => WebView?.CoreWebView2;
    }

    public MainWindow(AuthenticatedUser authenticatedUser)
    {
        _authenticatedUser = authenticatedUser;
        _config            = HubConfigService.Load();
        _webViewManager    = new WebViewHostManager(authenticatedUser.SidValue, _config.CacheFolder, _config.EnableDevTools);

        InitializeComponent();
        ApplyConfig();

        if (_config.IdleTimeoutMinutes > 0)
        {
            _idleMonitor = new IdleMonitor(TimeSpan.FromMinutes(_config.IdleTimeoutMinutes), IdleWarningDelay);
            _idleMonitor.Warning  += OnIdleWarning;
            _idleMonitor.Resumed  += OnIdleResumed;
            _idleMonitor.TimedOut += OnIdleTimedOut;
        }

        Loaded         += MainWindow_Loaded;
        Closing        += MainWindow_Closing;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    // ─── Config & UI init ────────────────────────────────────────────────────

    private void ApplyConfig()
    {
        Title                   = $"{_config.AppTitle} - {_authenticatedUser.DisplayName}";
        UserInfoText.Text       = _authenticatedUser.DisplayName;
        UserAvatarInitials.Text = GetInitials(_authenticatedUser.DisplayName);
        LogoutText.Text         = L10n.T("Main_Logout");
        BackButton.ToolTip      = L10n.T("Main_NavBack");
        ForwardButton.ToolTip   = L10n.T("Main_NavForward");
        RefreshButton.ToolTip   = L10n.T("Main_NavRefresh");
        HomeButton.ToolTip      = L10n.T("Main_Home");
        AddTabButton.ToolTip    = L10n.T("Main_NewTab");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _idleMonitor?.Start();

            var startupApps = _config.Apps.Where(a => a.OpenOnStartup).ToList();
            if (startupApps.Count == 0)
            {
                await OpenTabAsync(url: null, activate: true);
                return;
            }

            // Premier favori actif, les suivants préchargés en arrière-plan
            for (var i = 0; i < startupApps.Count; i++)
                await OpenTabAsync(startupApps[i].Url, activate: i == 0, title: startupApps[i].Name);
        }
        catch (Exception ex)
        {
            AppLog.Error("Ouverture des onglets de démarrage", ex);
        }
    }

    // ─── Création / fermeture d'onglets ──────────────────────────────────────

    /// <summary>
    /// Crée un onglet. url = null → page d'accueil. Si <paramref name="newWindowRequest"/> est fourni,
    /// le nouvel onglet devient la fenêtre demandée par window.open (conserve window.opener : SSO, OAuth…).
    /// </summary>
    private async Task<BrowserTab?> OpenTabAsync(string? url, bool activate, string? title = null,
                                                 CoreWebView2NewWindowRequestedEventArgs? newWindowRequest = null)
    {
        var tab = new BrowserTab
        {
            Key    = $"tab-{++_tabCounter}",
            Title  = title ?? (url is null ? L10n.T("Main_Home") : L10n.T("Main_NewTab")),
            IsHome = url is null && newWindowRequest is null
        };
        _tabs.Add(tab);

        try
        {
            var webView = _webViewManager.GetOrCreate(tab.Key);
            webView.Visibility = Visibility.Hidden;
            tab.WebView = webView;

            // Le contrôle doit être dans l'arbre visuel pour que WebView2 s'initialise.
            BrowserHost.Children.Add(webView);

            if (activate) ActivateTab(tab);
            else          RebuildTabsBar();

            await _webViewManager.EnsureInitializedAsync(tab.Key);
            HookCoreEvents(tab);

            if (newWindowRequest is not null)
                newWindowRequest.NewWindow = tab.Core;
            else if (url is null)
                NavigateHome(tab);
            else
                tab.Core!.Navigate(url);

            if (tab == _activeTab) UpdateNavBar();
            return tab;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Création de l'onglet {tab.Title} ({url})", ex);
            CloseTab(tab, openHomeIfEmpty: false);
            MessageBox.Show(this, L10n.T("Msg_LoadError", tab.Title, ex.Message),
                L10n.T("Msg_Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
    }

    private void CloseTab(BrowserTab tab, bool openHomeIfEmpty = true)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0) return;

        _tabs.Remove(tab);
        if (tab.WebView is not null) BrowserHost.Children.Remove(tab.WebView);
        _webViewManager.Remove(tab.Key);
        tab.WebView = null;

        if (_activeTab == tab)
        {
            _activeTab = null;
            if (_tabs.Count == 0)
            {
                if (openHomeIfEmpty) _ = OpenTabAsync(url: null, activate: true);
                else                 RebuildTabsBar();
                return;
            }
            ActivateTab(_tabs[Math.Min(index, _tabs.Count - 1)]);
        }
        else
        {
            RebuildTabsBar();
        }
    }

    private void ActivateTab(BrowserTab tab)
    {
        _activeTab = tab;

        foreach (var t in _tabs)
            if (t.WebView is not null)
                t.WebView.Visibility = t == tab ? Visibility.Visible : Visibility.Hidden;

        RebuildTabsBar();
        UpdateNavBar();
        ScrollActiveTabIntoView();

        if (!AddressBar.IsKeyboardFocused) tab.WebView?.Focus();
    }

    private void NavigateHome(BrowserTab tab)
    {
        if (tab.Core is null) return;
        tab.IsHome = true;
        tab.Title  = L10n.T("Main_Home");
        tab.Core.NavigateToString(BuildHomeHtml());
        RebuildTabsBar();
    }

    // ─── Événements WebView2 (par onglet) ────────────────────────────────────

    private void HookCoreEvents(BrowserTab tab)
    {
        var core = tab.Core;
        if (core is null) return;

        core.SourceChanged += (_, _) =>
        {
            if (IsWebSource(core.Source)) tab.IsHome = false;
            if (tab == _activeTab) UpdateNavBar();
        };

        core.HistoryChanged += (_, _) =>
        {
            if (tab == _activeTab) UpdateNavBar();
        };

        core.NavigationStarting += (_, e) =>
        {
            if (!UrlPolicy.IsAllowed(e.Uri, _config.AllowedHosts))
            {
                e.Cancel = true;
                System.Diagnostics.Trace.WriteLine($"Navigation bloquée (liste blanche) : {e.Uri}");
                var blockedUrl = e.Uri;
                Dispatcher.BeginInvoke(() => core.NavigateToString(BuildBlockedHtml(blockedUrl)));
                return;
            }

            tab.IsLoading = true;
            if (tab == _activeTab) UpdateNavBar();
        };

        core.NavigationCompleted += (_, e) =>
        {
            tab.IsLoading = false;
            if (!e.IsSuccess)
                System.Diagnostics.Trace.WriteLine($"[{tab.Key}] échec de navigation : {e.WebErrorStatus} ({core.Source})");
            if (tab == _activeTab) UpdateNavBar();
        };

        core.DocumentTitleChanged += (_, _) =>
        {
            var t = core.DocumentTitle;
            if (tab.IsHome)
                tab.Title = L10n.T("Main_Home");
            else if (!string.IsNullOrWhiteSpace(t) && t != "about:blank")
                tab.Title = t;
            RebuildTabsBar();
        };

        // target="_blank" / window.open → nouvel onglet Hub (même profil, même cloisonnement)
        core.NewWindowRequested += async (_, e) =>
        {
            if (!UrlPolicy.IsAllowed(e.Uri, _config.AllowedHosts))
            {
                e.Handled = true;
                System.Diagnostics.Trace.WriteLine($"Nouvelle fenêtre bloquée (liste blanche) : {e.Uri}");
                return;
            }

            var deferral = e.GetDeferral();
            try
            {
                e.Handled = true;
                await OpenTabAsync(e.Uri, activate: true, newWindowRequest: e);
            }
            finally
            {
                deferral.Complete();
            }
        };

        // Fenêtre fermée par le site (window.close) → fermer l'onglet
        core.WindowCloseRequested += (_, _) => Dispatcher.BeginInvoke(() => CloseTab(tab));

        core.ProcessFailed += (_, e) =>
        {
            System.Diagnostics.Trace.WriteLine($"[{tab.Key}] processus WebView2 en échec : {e.ProcessFailedKind} ({e.Reason})");

            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                // Le moteur entier est perdu : seule une reconnexion le recrée proprement.
                Dispatcher.BeginInvoke(() =>
                {
                    // Un seul message même si tous les onglets signalent la même panne
                    if (_isDisposing || _browserCrashHandled) return;
                    _browserCrashHandled = true;
                    ConnectionLogService.LogLogout(_authenticatedUser.SamAccountName);
                    MessageBox.Show(this, L10n.T("Main_BrowserCrashed"), L10n.T("Msg_Error"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    RequestedLogout = true;
                    Close();
                });
            }
            else if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                                         or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                Dispatcher.BeginInvoke(() => { try { core.Reload(); } catch { /* onglet fermé */ } });
            }
        };
    }

    // ─── Barre des onglets ───────────────────────────────────────────────────

    private void RebuildTabsBar()
    {
        TabsPanel.Children.Clear();
        foreach (var tab in _tabs)
            TabsPanel.Children.Add(BuildTabItem(tab));
    }

    private void ScrollActiveTabIntoView()
    {
        if (_activeTab is null) return;
        var index = _tabs.IndexOf(_activeTab);
        if (index >= 0 && index < TabsPanel.Children.Count && TabsPanel.Children[index] is FrameworkElement fe)
            fe.BringIntoView();
    }

    private Border BuildTabItem(BrowserTab tab)
    {
        var isActive = tab == _activeTab;

        var label = new TextBlock
        {
            Text                = string.IsNullOrWhiteSpace(tab.Title) ? L10n.T("Main_NewTab") : tab.Title,
            FontSize            = 12,
            Foreground          = new SolidColorBrush(isActive
                                    ? Color.FromRgb(0x0F, 0x4C, 0x8C)
                                    : Color.FromRgb(0x44, 0x4A, 0x52)),
            FontWeight          = isActive ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment   = VerticalAlignment.Center,
            TextTrimming        = TextTrimming.CharacterEllipsis,
            MaxWidth            = 160,
            Margin              = new Thickness(0, 0, 8, 0)
        };

        var closeBtn = new Button
        {
            Content           = "✕",
            FontSize          = 10,
            Width             = 18,
            Height            = 18,
            Padding           = new Thickness(0),
            Background        = Brushes.Transparent,
            BorderThickness   = new Thickness(0),
            Foreground        = new SolidColorBrush(Color.FromRgb(0x88, 0x90, 0x98)),
            Cursor            = Cursors.Hand,
            FocusVisualStyle  = null,
            VerticalAlignment = VerticalAlignment.Center,
            Tag               = tab,
            ToolTip           = L10n.T("Main_CloseTab"),
            Template          = BuildCloseButtonTemplate()
        };
        closeBtn.Click += CloseTab_Click;

        var inner = new StackPanel
        {
            Orientation       = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin            = new Thickness(12, 0, 6, 0)
        };
        inner.Children.Add(label);
        inner.Children.Add(closeBtn);

        var container = new Border
        {
            Background    = isActive ? Brushes.White : Brushes.Transparent,
            Margin        = new Thickness(2, 5, 0, 0),
            Cursor        = Cursors.Hand,
            Tag           = tab,
            Child         = inner,
            Height        = 33,
            MinWidth      = 120,
            MaxWidth      = 220,
            CornerRadius  = new CornerRadius(8, 8, 0, 0),
            ToolTip       = tab.Title
        };

        if (isActive)
        {
            container.Effect = new DropShadowEffect
            {
                Color       = Color.FromRgb(0, 0, 0),
                Opacity     = 0.08,
                BlurRadius  = 6,
                ShadowDepth = 0
            };
        }

        container.MouseLeftButtonDown += TabContainer_Click;
        container.MouseUp             += TabContainer_MouseUp;
        return container;
    }

    private static ControlTemplate BuildCloseButtonTemplate()
    {
        var tpl = new ControlTemplate(typeof(Button));

        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Bd";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetBinding(Border.BackgroundProperty,
            new System.Windows.Data.Binding("Background")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty,   VerticalAlignment.Center);
        border.AppendChild(presenter);

        tpl.VisualTree = border;

        tpl.Triggers.Add(new Trigger
        {
            Property = UIElement.IsMouseOverProperty,
            Value    = true,
            Setters  =
            {
                new Setter(Border.BackgroundProperty,
                    new SolidColorBrush(Color.FromArgb(0x22, 0xE0, 0x1B, 0x0D)), "Bd"),
                new Setter(Control.ForegroundProperty,
                    new SolidColorBrush(Color.FromRgb(0xE0, 0x1B, 0x0D)))
            }
        });

        return tpl;
    }

    private void TabContainer_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: BrowserTab tab } && tab != _activeTab)
            ActivateTab(tab);
    }

    private void TabContainer_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // Clic molette = fermer l'onglet (comme dans un navigateur)
        if (e.ChangedButton == MouseButton.Middle && sender is Border { Tag: BrowserTab tab })
        {
            e.Handled = true;
            CloseTab(tab);
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: BrowserTab tab }) CloseTab(tab);
    }

    private async void AddTab_Click(object sender, RoutedEventArgs e) =>
        await OpenTabAsync(url: null, activate: true);

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null) _ = OpenTabAsync(url: null, activate: true);
        else                    NavigateHome(_activeTab);
    }

    // ─── Pages internes (accueil, adresse bloquée) ──────────────────────────

    private const string InternalPageCss = """
  body{margin:0;font-family:'Segoe UI Variable Text','Segoe UI',sans-serif;
       background:linear-gradient(180deg,#F7F9FC 0%,#EEF2F8 100%);color:#1A1A1A;
       min-height:100vh;display:flex;flex-direction:column;align-items:center;padding:80px 24px;box-sizing:border-box;}
  h1{font-size:28px;font-weight:600;margin:0 0 8px;color:#0F4C8C;text-align:center;}
  p{color:#5A6470;font-size:14px;margin:0 0 40px;text-align:center;word-break:break-all;}
  .grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));
        gap:16px;max-width:900px;width:100%;}
  .card{background:#fff;border-radius:12px;padding:20px 18px;text-decoration:none;
        color:#1A1A1A;box-shadow:0 1px 3px rgba(0,0,0,.06);transition:.18s;
        display:flex;align-items:center;gap:14px;cursor:pointer;}
  .card:hover,.card:focus{transform:translateY(-2px);box-shadow:0 6px 16px rgba(0,0,0,.10);outline:none;}
  .pill{width:38px;height:38px;border-radius:50%;display:flex;align-items:center;
        justify-content:center;color:#fff;font-weight:700;font-size:14px;flex-shrink:0;}
  .name{font-size:14px;font-weight:600;}
""";

    private string BuildHomeHtml()
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset='utf-8'>")
          .Append("<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'\">")
          .Append("<title>").Append(Enc(L10n.T("Main_Home"))).Append("</title><style>")
          .Append(InternalPageCss)
          .Append("</style></head><body><h1>")
          .Append(Enc(_config.AppTitle))
          .Append("</h1><p>")
          .Append(Enc(_config.Apps.Count > 0 ? L10n.T("Main_HomeSubtitle") : L10n.T("Main_HomeEmpty")))
          .Append("</p><div class='grid'>");

        for (var i = 0; i < _config.Apps.Count; i++)
        {
            var app   = _config.Apps[i];
            var color = AvatarColor(i);
            var hex   = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            var init  = GetInitials(app.Name)[..1];

            sb.Append($"<a class='card' href='{Enc(app.Url)}'>")
              .Append($"<div class='pill' style='background:{hex}'>{Enc(init)}</div>")
              .Append("<div class='name'>").Append(Enc(app.Name)).Append("</div></a>");
        }

        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static string BuildBlockedHtml(string url) =>
        "<!doctype html><html><head><meta charset='utf-8'>" +
        "<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'\">" +
        $"<title>{Enc(L10n.T("Main_BlockedTitle"))}</title><style>{InternalPageCss}</style></head><body>" +
        $"<h1>{Enc(L10n.T("Main_BlockedTitle"))}</h1><p>{Enc(L10n.T("Main_BlockedText", url))}</p></body></html>";

    private static string Enc(string s) => WebUtility.HtmlEncode(s);

    // ─── Barre de navigation ─────────────────────────────────────────────────

    private static bool IsWebSource(string? src) =>
        src is not null
        && (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
         || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private void UpdateNavBar()
    {
        var core = _activeTab?.Core;
        var src  = core?.Source ?? string.Empty;
        var web  = IsWebSource(src) && _activeTab is { IsHome: false };

        if (!AddressBar.IsKeyboardFocused)
            AddressBar.Text = web ? src : string.Empty;

        var https = web && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        LockIcon.Text       = https ? "\U0001F512" : "\u24D8";
        LockIcon.Foreground = new SolidColorBrush(https ? Color.FromRgb(0x2E, 0xA0, 0x43) : Color.FromRgb(0x88, 0x90, 0x98));
        LockIcon.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        LockIcon.ToolTip    = https ? L10n.T("Main_Secure") : L10n.T("Main_NotSecure");

        BackButton.IsEnabled    = core?.CanGoBack    ?? false;
        ForwardButton.IsEnabled = core?.CanGoForward ?? false;

        var loading = _activeTab?.IsLoading ?? false;
        RefreshIcon.Text      = loading ? "✕" : "↻";
        LoadingBar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Back_Click(object sender, RoutedEventArgs e)    => _activeTab?.Core?.GoBack();
    private void Forward_Click(object sender, RoutedEventArgs e) => _activeTab?.Core?.GoForward();

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var tab = _activeTab;
        if (tab?.Core is null) return;

        if (tab.IsLoading)  tab.Core.Stop();
        else if (tab.IsHome) NavigateHome(tab);
        else                tab.Core.Reload();
    }

    private void AddressBar_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _activeTab?.WebView?.Focus();   // perte de focus → UpdateNavBar restaure l'adresse
            UpdateNavBar();
            return;
        }

        if (e.Key != Key.Enter) return;
        e.Handled = true;

        var tab = _activeTab;
        if (tab?.Core is null) return;

        var uri = UrlPolicy.NormalizeAddressInput(AddressBar.Text);
        if (uri is null)
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }

        tab.IsHome = false;
        tab.Core.Navigate(uri.AbsoluteUri);
        tab.WebView?.Focus();
    }

    private void AddressBar_GotFocus(object sender, RoutedEventArgs e)
    {
        AddressBar.SelectAll();
        AddressBarBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        AddressBarBorder.Background  = new SolidColorBrush(Colors.White);
    }

    private void AddressBar_LostFocus(object sender, RoutedEventArgs e)
    {
        AddressBarBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xE2, 0xE8));
        AddressBarBorder.Background  = new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF8));
        UpdateNavBar();
    }

    // ─── Raccourcis clavier ──────────────────────────────────────────────────

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl  = Keyboard.Modifiers == ModifierKeys.Control;
        var alt   = Keyboard.Modifiers == ModifierKeys.Alt;
        var shift = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        var key   = e.Key == Key.System ? e.SystemKey : e.Key;

        if (ctrl && key == Key.T)                       { e.Handled = true; _ = OpenTabAsync(null, activate: true); }
        else if (ctrl && key is Key.W or Key.F4)        { e.Handled = true; if (_activeTab is not null) CloseTab(_activeTab); }
        else if (ctrl && key == Key.L || key == Key.F6) { e.Handled = true; AddressBar.Focus(); AddressBar.SelectAll(); }
        else if (ctrl && key == Key.Tab)                { e.Handled = true; CycleTab(+1); }
        else if (shift && key == Key.Tab)               { e.Handled = true; CycleTab(-1); }
        else if (alt && key == Key.Left)                { e.Handled = true; _activeTab?.Core?.GoBack(); }
        else if (alt && key == Key.Right)               { e.Handled = true; _activeTab?.Core?.GoForward(); }
        else if (alt && key == Key.Home)                { e.Handled = true; Home_Click(this, new RoutedEventArgs()); }
    }

    private void CycleTab(int delta)
    {
        if (_tabs.Count < 2 || _activeTab is null) return;
        var i = (_tabs.IndexOf(_activeTab) + delta + _tabs.Count) % _tabs.Count;
        ActivateTab(_tabs[i]);
    }

    // ─── Défilement horizontal de la barre d'onglets à la molette ───────────

    private void TabsScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    // ─── Inactivité ──────────────────────────────────────────────────────────

    private void OnIdleWarning(TimeSpan remaining)
    {
        IdleBannerText.Text   = L10n.T("Main_IdleWarning", Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));
        IdleBanner.Visibility = Visibility.Visible;
    }

    private void OnIdleResumed() => IdleBanner.Visibility = Visibility.Collapsed;

    private void OnIdleTimedOut()
    {
        System.Diagnostics.Trace.WriteLine($"Déconnexion pour inactivité : {_authenticatedUser.SamAccountName}");
        ConnectionLogService.LogIdleLogout(_authenticatedUser.SamAccountName);
        _idleLogout     = true;
        RequestedLogout = true;
        Close();
    }

    // ─── Déconnexion / fermeture ─────────────────────────────────────────────

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        ConnectionLogService.LogLogout(_authenticatedUser.SamAccountName);
        RequestedLogout = true;
        Close();
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isDisposing) return;
        _isDisposing = true;
        Loaded         -= MainWindow_Loaded;
        Closing        -= MainWindow_Closing;
        PreviewKeyDown -= MainWindow_PreviewKeyDown;

        if (!RequestedLogout)
            ConnectionLogService.LogWindowClosed(_authenticatedUser.SamAccountName);

        System.Diagnostics.Trace.WriteLine(
            $"Fin de session {_authenticatedUser.SamAccountName} ({(_idleLogout ? "inactivité" : RequestedLogout ? "déconnexion" : "fermeture")})");

        _idleMonitor?.Dispose();
        BrowserHost.Children.Clear();
        _webViewManager.Dispose();
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    private static string GetInitials(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return "?";
        var parts = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            ? $"{char.ToUpper(parts[0][0])}{char.ToUpper(parts[^1][0])}"
            : char.ToUpper(parts[0][0]).ToString();
    }

    private static Color AvatarColor(int index)
    {
        var palette = new[]
        {
            Color.FromRgb(0x0F, 0x4C, 0x8C),
            Color.FromRgb(0x2E, 0xA0, 0x43),
            Color.FromRgb(0xE0, 0x1B, 0x0D),
            Color.FromRgb(0xC2, 0x41, 0x0E),
            Color.FromRgb(0x6F, 0x42, 0xC1),
            Color.FromRgb(0x0E, 0x86, 0xAB),
            Color.FromRgb(0xD8, 0x3A, 0x9C),
            Color.FromRgb(0x4E, 0x5D, 0x6C)
        };
        return palette[Math.Abs(index) % palette.Length];
    }
}
