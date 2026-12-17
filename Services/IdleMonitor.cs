using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Hub.Services;

/// <summary>
/// Détecte l'inactivité clavier/souris de la session Windows (GetLastInputInfo).
/// Fonctionne aussi quand le focus est dans WebView2 (fenêtre native hors WPF).
/// </summary>
public sealed class IdleMonitor : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _warning;
    private bool _warned;

    /// <summary>Levé une fois quand il reste <c>warning</c> avant la déconnexion.</summary>
    public event Action<TimeSpan>? Warning;

    /// <summary>Levé quand le délai d'inactivité est atteint.</summary>
    public event Action? TimedOut;

    /// <summary>Levé quand l'utilisateur redevient actif après un avertissement.</summary>
    public event Action? Resumed;

    public IdleMonitor(TimeSpan timeout, TimeSpan warning)
    {
        _timeout = timeout;
        _warning = warning < timeout ? warning : TimeSpan.Zero;
        _timer   = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += OnTick;
    }

    public void Start() => _timer.Start();

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var idle = GetIdleTime();

        if (idle >= _timeout)
        {
            _timer.Stop();
            TimedOut?.Invoke();
            return;
        }

        if (_warning > TimeSpan.Zero && idle >= _timeout - _warning)
        {
            if (!_warned)
            {
                _warned = true;
                Warning?.Invoke(_timeout - idle);
            }
        }
        else if (_warned)
        {
            _warned = false;
            Resumed?.Invoke();
        }
    }

    public static TimeSpan GetIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;

        // Environment.TickCount et dwTime bouclent tous deux sur 32 bits : la soustraction non signée reste juste.
        var elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsed);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
