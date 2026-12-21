using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Ventanas y sesión: abrir, recordar dónde estaban, guardar las pestañas al momento y recuperarse de un fallo del motor.</summary>
partial class MainForm
{
    /// <summary>Sesión con la que se abre esta ventana (null = vacía).</summary>
    readonly Session? _restore;

    // ------------------------------------------------------------------ abrir ventanas

    /// <summary>Al arrancar: las ventanas de la última vez, con sus pestañas (o una vacía).</summary>
    public static void OpenInitialWindows(string? startUrl)
    {
        var s = Store.LoadSession();
        // Con "Seguir donde lo dejaste" apagado se conserva solo el sitio de la ventana.
        if (s != null && !Store.Settings.RestoreSession) s = new Session { Window = s.Window, Maximized = s.Maximized };
        new MainForm(startUrl, restore: s).Show();
        foreach (var o in (s?.Others ?? []).Where(o => o.Tabs.Count > 0).Take(20)) new MainForm(null, restore: o).Show();
    }

    void OpenNewWindow(string? url = null) => new MainForm(url).Show();

    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd, int cmd);

    /// <summary>Otra copia de Jet (un enlace desde otra app, o abrir Jet otra vez) pide abrir algo aquí.</summary>
    public static void OpenFromOtherInstance(string url)
    {
        // La última ventana normal usada. Nunca una privada: si solo queda una privada, se abre una normal.
        var w = Windows.LastOrDefault(x => !x.IsPrivate && !x.IsDisposed);
        if (w == null) { new MainForm(string.IsNullOrWhiteSpace(url) ? null : url).Show(); return; }
        if (w.WindowState == FormWindowState.Minimized) ShowWindow(w.Handle, 9); // SW_RESTORE: vuelve maximizada si lo estaba
        w.Activate();
        w.BringToFront();
        if (!string.IsNullOrWhiteSpace(url)) w.NewTab(w.Resolve(url) ?? url, true);
        else if (w.ActiveTab?.IsNewTab != true) w.NewTab(null, true);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // La lista queda ordenada por uso: la última es la más reciente.
        if (Windows.Remove(this)) Windows.Add(this);
    }

    /// <summary>Coloca la ventana donde estaba, si ese sitio sigue existiendo (pantalla desconectada, otra resolución…).</summary>
    void PlaceWindow()
    {
        var saved = _restore;
        if (saved?.Window is { Length: 4 } r && r[2] >= MinimumSize.Width && r[3] >= MinimumSize.Height)
        {
            var b = new Rectangle(r[0], r[1], r[2], r[3]);
            var grip = new Rectangle(b.X + 40, b.Y + 4, Math.Max(1, b.Width - 80), S(30)); // lo que se agarra para moverla
            if (Screen.AllScreens.Any(sc => { var i = Rectangle.Intersect(sc.WorkingArea, grip); return i.Width >= S(120) && i.Height > 0; }))
            {
                Bounds = b;
                if (saved.Maximized) WindowState = FormWindowState.Maximized;
                return;
            }
        }
        // Una ventana más: como la anterior, un poco desplazada. La primera: centrada.
        var other = Windows.LastOrDefault(w => !w.IsDisposed);
        var area = (other != null ? Screen.FromHandle(other.Handle) : Screen.PrimaryScreen!).WorkingArea;
        if (other != null)
        {
            var o = other.WindowState == FormWindowState.Normal ? other.Bounds : other.RestoreBounds;
            int d = S(36);
            var b = new Rectangle(o.X + d, o.Y + d, Math.Min(o.Width, area.Width), Math.Min(o.Height, area.Height));
            if (b.Right > area.Right) b.X = area.X + S(24);
            if (b.Bottom > area.Bottom) b.Y = area.Y + S(24);
            Bounds = b;
            return;
        }
        int w0 = Math.Min(S(1280), area.Width - S(80)), h0 = Math.Min(S(820), area.Height - S(60));
        Bounds = new Rectangle(area.X + (area.Width - w0) / 2, area.Y + (area.Height - h0) / 2, w0, h0);
        if (_restore?.Maximized == true) WindowState = FormWindowState.Maximized;
    }

    // ------------------------------------------------------------------ guardar la sesión

    static System.Windows.Forms.Timer? _sessionTimer;
    /// <summary>Se está cerrando todo (Salir, apagar Windows): la sesión ya guardada incluye todas las ventanas.</summary>
    static bool _quitting;

    /// <summary>
    /// Algo ha cambiado en las pestañas: se guarda la sesión a los 3 segundos. Así, si se va la luz o el
    /// equipo se cuelga, no se pierde nada. Sin cambios no hay ningún temporizador en marcha.
    /// </summary>
    void SessionChanged()
    {
        if (IsPrivate || _quitting) return;
        if (_sessionTimer == null)
        {
            _sessionTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            _sessionTimer.Tick += (_, _) => { _sessionTimer!.Stop(); SaveSessions(); };
        }
        if (!_sessionTimer.Enabled) _sessionTimer.Start();
    }

    static void SaveSessions(MainForm? closing = null)
    {
        if (_quitting) return;
        // La ventana que se cierra no cuenta si quedan más (como en Chrome); si es la última, se guarda.
        var all = Windows.Where(w => !w.IsPrivate && !w.IsDisposed && w._ready).ToList();
        if (closing != null && all.Count > 1) all.Remove(closing);
        if (all.Count == 0) return;
        try
        {
            var main = all[^1].BuildSession();
            main.Others = all.Take(all.Count - 1).Select(w => w.BuildSession()).ToList();
            Store.SaveSession(main);
        }
        catch (Exception ex) { Program.LogError(ex); }
    }

    /// <summary>Cierra todas las ventanas recordándolas todas.</summary>
    void Quit()
    {
        if (!ConfirmDownloads(Windows)) return;
        SaveSessions();
        _quitting = true;
        foreach (var w in Windows.ToList()) w.Close();
        if (Windows.Count > 0) _quitting = false; // alguna no se ha cerrado
    }

    /// <summary>Cerrar corta las descargas en curso: se pregunta antes.</summary>
    bool ConfirmDownloads(IEnumerable<MainForm> windows)
    {
        int n = windows.Sum(w => w._downloads.Count(d => d.State == "en curso"));
        if (n == 0) return true;
        return MessageBox.Show(this, n == 1 ? "Hay una descarga en curso. Si cierras, se cancelará.\n\n¿Cerrar de todos modos?"
            : $"Hay {n} descargas en curso. Si cierras, se cancelarán.\n\n¿Cerrar de todos modos?", "Jet", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        // Nada de esta ventana sigue funcionando por detrás.
        foreach (var t in new[] { _sleepTimer, _spinTimer, _previewTimer, _syncTimer, _compactTimer }) t?.Dispose();
        bool syncing = _syncTimer != null;
        _syncTimer = null; _compactTimer = null;
        if (syncing) Windows.FirstOrDefault(w => w != this && !w.IsPrivate && !w.IsDisposed)?.StartSyncTimer(); // la sincronización sigue en otra ventana
        Adblock.EngineChanged -= OnAdblockChanged;
        _preview?.Dispose();
        _toast?.Dispose();
        _suggest?.Dispose();
        foreach (var t in _tabs) { t.Favicon?.Dispose(); t.Thumb?.Dispose(); }
    }

    // ------------------------------------------------------------------ fallos del motor

    static Task<CoreWebView2Environment>? _envTask;
    DateTime _lastRecover;

    /// <summary>El proceso principal del motor ha muerto: se arranca otro y se recargan las pestañas a la vista.</summary>
    async void RecoverEngine()
    {
        if (IsDisposed || _env == null || (DateTime.UtcNow - _lastRecover).TotalSeconds < 5) return;
        _lastRecover = DateTime.UtcNow;
        Program.LogError(new InvalidOperationException("El motor web se cerró; se reinicia."));
        _env = null;
        _envTask = null; // la primera ventana que llegue lo vuelve a crear; las demás comparten
        _glance?.Close();
        _openPanel = null;
        _panelViews.Clear();
        _shown.Clear();
        _readerOn.Clear();
        _downloadViews.Clear();
        foreach (var d in _downloads) if (d.State == "en curso") d.State = "error"; // se cortaron con el motor
        foreach (var t in _tabs)
        {
            try { t.Controller?.Close(); } catch { }
            t.Unload();
        }
        LayoutChrome(); Invalidate();
        await Task.Delay(300);
        try { _env = await GetEnvironment(); }
        catch (Exception ex) { Program.LogError(ex); return; }
        if (IsDisposed) return;
        LayoutContent();
        Toast("El motor web se ha reiniciado. Tus pestañas siguen aquí.");
    }

    /// <summary>La página de una pestaña se ha caído: se recarga sola, pero no en bucle.</summary>
    void OnPageCrashed(Tab tab)
    {
        if (tab.Core == null) return;
        var now = DateTime.UtcNow;
        tab.Crashes = (now - tab.LastCrash).TotalSeconds < 60 ? tab.Crashes + 1 : 1;
        tab.LastCrash = now;
        tab.Loading = false;
        UpdateSpinner();
        if (tab.Crashes <= 2) { try { tab.Core.Reload(); } catch { } }
        else Toast("Esta página falla una y otra vez", "Reintentar", () => { tab.Crashes = 0; tab.Core?.Reload(); });
    }
}
