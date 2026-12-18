using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Apariencia en vivo: tema, color de la web, Mica, modo compacto y aplicar ajustes.</summary>
partial class MainForm
{
    public static readonly List<MainForm> Windows = [];

    // ------------------------------------------------------------------ aplicar ajustes

    /// <summary>Tras cambiar ajustes (página de ajustes, menús, mods): se recalcula solo lo necesario.</summary>
    public void ApplySettings(bool fontsChanged = false)
    {
        Theme.Invalidate();
        Theme.Apply(TintForActive());
        if (fontsChanged) { _family = null; CreateFonts(); }
        ApplyDensity();
        BuildShortcutMap();
        ApplyWindowColors();
        ConfigureCompactPolling();
        foreach (var t in _tabs) t.SiteScriptHost = ""; // próximas cargas: CSS, gestos, rendimiento al día
        foreach (var t in _tabs.Where(t => t.Core != null))
            if (t.Core!.Source is { } src && Uri.TryCreate(src, UriKind.Absolute, out var u)) _ = RegisterSiteScript(t, src, u.Host);
        var anyCore = _tabs.FirstOrDefault(t => t.Core != null)?.Core;
        if (anyCore != null) ApplyColorScheme(anyCore);
        LayoutChrome();
        Invalidate();
        BroadcastToInternal("theme", Theme.CssVarsJson());
    }

    /// <summary>Otra copia de Jet (un enlace desde otra app, o abrir Jet otra vez) pide abrir algo aquí.</summary>
    public static void OpenFromOtherInstance(string url)
    {
        var w = Windows.Where(x => !x.IsPrivate && !x.IsDisposed).OrderByDescending(x => x == Form.ActiveForm).FirstOrDefault()
                ?? Windows.FirstOrDefault(x => !x.IsDisposed);
        if (w == null) return;
        if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
        w.Activate();
        w.BringToFront();
        w.NewTab(string.IsNullOrWhiteSpace(url) ? null : w.Resolve(url) ?? url, true);
    }

    public static void ApplySettingsAll(bool fontsChanged = false)
    {
        foreach (var w in Windows.ToList()) w.ApplySettings(fontsChanged);
    }

    /// <summary>Cambia un ajuste desde la propia interfaz (menús) y lo aplica en todas las ventanas.</summary>
    void PatchSetting(string key, object value)
    {
        var patch = new JsonObject { [key] = value switch { bool b => JsonValue.Create(b), int i => JsonValue.Create(i), string s => JsonValue.Create(s), _ => null } };
        Store.PatchSettings(patch);
        ApplySettingsAll();
        BroadcastSettings();
    }

    void ApplyWindowColors()
    {
        if (!IsHandleCreated) return;
        int dark = Theme.IsDark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        int border = ColorTranslator.ToWin32(IsPrivate ? Color.FromArgb(120, 90, 190) : Theme.Frame);
        DwmSetWindowAttribute(Handle, 34, ref border, 4);
        BackColor = Theme.Content;
    }

    // ------------------------------------------------------------------ color según la web

    Color? TintForActive()
    {
        if (!Store.Settings.AdaptiveColor || IsPrivate) return null;
        var t = ActiveTab;
        return t == null || t.IsNewTab || t.IsInternal ? null : t.ThemeColor;
    }

    void ApplyAdaptiveColor()
    {
        if (!Store.Settings.AdaptiveColor && !_tinted) return;
        _tinted = Store.Settings.AdaptiveColor;
        if (Theme.Apply(TintForActive())) { ApplyWindowColors(); Invalidate(); }
    }
    bool _tinted;

    // ------------------------------------------------------------------ Mica (fondo de pantalla difuminado)

    static Bitmap? _wallpaper;
    static string _wallpaperPath = "";
    static bool _wallpaperDirty = true;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, System.Text.StringBuilder buf, int winIni);

    /// <summary>
    /// Mica auténtica necesita composición con transparencia, que choca con el texto GDI. Aquí se imita
    /// como hace Windows: el fondo de pantalla, muy reducido y difuminado, bajo un velo del color del tema.
    /// Coste: una imagen diminuta (≈ 1/16 de la pantalla) en memoria; se pinta solo en el marco.
    /// </summary>
    bool PaintMica(Graphics g, Rectangle r, Color tint, float alpha)
    {
        var wp = Wallpaper();
        if (wp == null) return false;
        var screen = Screen.FromHandle(Handle).Bounds;
        var origin = PointToScreen(Point.Empty);
        float sx = wp.Width / (float)screen.Width, sy = wp.Height / (float)screen.Height;
        var src = new RectangleF((origin.X - screen.X + r.X) * sx, (origin.Y - screen.Y + r.Y) * sy, r.Width * sx, r.Height * sy);
        var oldI = g.InterpolationMode; var oldS = g.SmoothingMode; var oldP = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(wp, r, src, GraphicsUnit.Pixel);
        using (var veil = new SolidBrush(Color.FromArgb((int)(alpha * 255), tint))) g.FillRectangle(veil, r);
        g.InterpolationMode = oldI; g.SmoothingMode = oldS; g.PixelOffsetMode = oldP;
        return true;
    }

    static Bitmap? Wallpaper()
    {
        if (!_wallpaperDirty) return _wallpaper; // solo se vuelve a mirar si Windows avisa de un cambio
        _wallpaperDirty = false;
        try
        {
            var sb = new System.Text.StringBuilder(520);
            SystemParametersInfo(0x73, sb.Capacity, sb, 0); // SPI_GETDESKWALLPAPER
            var path = sb.ToString();
            if (path == _wallpaperPath) return _wallpaper;
            _wallpaperPath = path;
            _wallpaper?.Dispose(); _wallpaper = null;
            if (!File.Exists(path)) return null;
            using var src = Image.FromFile(path);
            // Reducir mucho y difuminar: queda el color, no el dibujo (como Mica).
            int w = 96, h = Math.Max(1, src.Height * w / Math.Max(1, src.Width));
            var small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(src, 0, 0, w, h); }
            BoxBlur(small, 6); BoxBlur(small, 6);
            _wallpaper = small;
            return _wallpaper;
        }
        catch { return null; }
    }

    static void BoxBlur(Bitmap bmp, int radius)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        int w = bmp.Width, h = bmp.Height, stride = data.Stride;
        var px = new byte[stride * h];
        Marshal.Copy(data.Scan0, px, 0, px.Length);
        var tmp = new byte[px.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            bool horiz = pass == 0;
            int len = horiz ? w : h, lines = horiz ? h : w;
            for (int line = 0; line < lines; line++)
                for (int i = 0; i < len; i++)
                {
                    int b = 0, gg = 0, r = 0, n = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int j = Math.Clamp(i + k, 0, len - 1);
                        int o = horiz ? line * stride + j * 4 : j * stride + line * 4;
                        b += px[o]; gg += px[o + 1]; r += px[o + 2]; n++;
                    }
                    int d = horiz ? line * stride + i * 4 : i * stride + line * 4;
                    tmp[d] = (byte)(b / n); tmp[d + 1] = (byte)(gg / n); tmp[d + 2] = (byte)(r / n); tmp[d + 3] = 255;
                }
            Array.Copy(tmp, px, px.Length);
        }
        Marshal.Copy(px, 0, data.Scan0, px.Length);
        bmp.UnlockBits(data);
    }

    // ------------------------------------------------------------------ modo compacto

    bool _compactReveal;
    System.Windows.Forms.Timer? _compactTimer;
    DateTime _compactLeft = DateTime.MaxValue;

    /// <summary>
    /// Solo con el modo compacto activado hay un temporizador (8 veces por segundo, sin coste apreciable):
    /// mira si el ratón está en el borde superior para mostrar la barra.
    /// </summary>
    void ConfigureCompactPolling()
    {
        bool need = Store.Settings.Compact && !_fullscreen;
        if (need && _compactTimer == null)
        {
            _compactTimer = new System.Windows.Forms.Timer { Interval = 120 };
            _compactTimer.Tick += (_, _) => CompactTick();
            _compactTimer.Start();
        }
        else if (!need && _compactTimer != null)
        {
            _compactTimer.Dispose();
            _compactTimer = null;
            _compactReveal = false;
        }
    }

    void CompactTick()
    {
        if (WindowState == FormWindowState.Minimized || !ContainsFocus && Form.ActiveForm != this && _popup == null) { if (_compactReveal && !_editing) HideChromeSoon(); return; }
        var p = PointToClient(Cursor.Position);
        bool inside = ClientRectangle.Contains(p);
        if (!_compactReveal)
        {
            bool edge = inside && (p.Y <= S(6) || (!Horizontal && (Store.Settings.TabLayout == "derecha" ? p.X >= ClientSize.Width - S(6) : p.X <= S(6))));
            if (edge) RevealChrome();
            return;
        }
        // Visible: se esconde al alejarse de la barra (salvo editando la dirección o con un menú abierto).
        bool overChrome = inside && (p.Y < _rContent.Y || _rVTabs.Contains(p) || _rPanelBar.Contains(p));
        if (overChrome || _editing || _popup != null) { _compactLeft = DateTime.MaxValue; return; }
        HideChromeSoon();
    }

    void HideChromeSoon()
    {
        if (_compactLeft == DateTime.MaxValue) _compactLeft = DateTime.UtcNow;
        else if ((DateTime.UtcNow - _compactLeft).TotalMilliseconds > 700)
        {
            _compactReveal = false;
            _compactLeft = DateTime.MaxValue;
            LayoutChrome(); Invalidate();
        }
    }

    void RevealChrome()
    {
        if (!Store.Settings.Compact || _compactReveal) return;
        _compactReveal = true;
        _compactLeft = DateTime.MaxValue;
        LayoutChrome(); Invalidate();
    }
}
