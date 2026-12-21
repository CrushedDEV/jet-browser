using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

enum HitKind
{
    None, Caption, Tab, TabClose, TabAudio, NewTab, Min, Max, Close, Tool, Omnibox, Shield, Star, Reader, SiteInfo,
    Menu, Ext, ExtIcon, Install, Group, Space, Bookmark, BookmarkMore, PanelIcon, PanelEdge, SplitDivider, VToggle, VScroll,
}

readonly record struct Hit(HitKind Kind, int Index = -1);

/// <summary>Glifos de Windows (Segoe Fluent Icons / MDL2): nítidos a cualquier escala y sin coste.</summary>
static class G
{
    public const string Home = "\uE80F", Download = "\uE896", Camera = "\uE722", Star = "\uE734", StarFill = "\uE735",
        Reading = "\uE736", Pip = "\uE8A7", Note = "\uE70B", Bolt = "\uE945", Pane = "\uE8A0", Tiles = "\uECA5",
        Folder = "\uE8B7", Add = "\uE710", ChevronDown = "\uE70D", ChevronRight = "\uE76C", ChevronLeft = "\uE76B",
        Check = "\uE73E", More = "\uE712", Settings = "\uE713";
}

/// <summary>Ventana principal: todo pintado a mano (pestañas, barra, marcadores, paneles).</summary>
public sealed partial class MainForm : Form
{
    public const string NewTabUrl = "https://jet.local/nueva.html";
    public const string WelcomeUrl = "https://jet.local/bienvenida.html";

    readonly List<Tab> _tabs = [];
    int _active = -1;
    readonly Stack<(string url, string title)> _closed = new();
    readonly string? _startUrl;
    public readonly bool IsPrivate;

    // Métricas lógicas (se escalan con S()); dependen de la densidad elegida.
    int StripH = 42, ToolbarH = 44, BtnSize = 34, TabH = 32, BarH = 30;
    const int TabMinW = 44, WinBtnW = 46, VTabW = 248, VTabCollapsedW = 52, PanelBarW = 44;

    // Zonas
    Rectangle _rStrip, _rToolbar, _rBar, _rVTabs, _rPanelBar, _rPanel, _rContent;
    Rectangle _rMin, _rMax, _rClose, _rNewTab, _rOmni, _rShield, _rDark, _rMenu, _rSiteInfo, _rStar, _rReader, _rVToggle, _rSpaceBtn;
    readonly List<(string id, Rectangle r)> _tools = [];
    Hit _hover, _pressed;
    Point _pressPt;
    bool _draggingTab;
    int _vScroll;

    Font _fTab = null!, _fUrl = null!, _fBadge = null!, _fSmall = null!, _fGlyphS = null!, _fMenu = null!;
    readonly TextBox _url;
    bool _editing, _suppressComplete;
    readonly System.Windows.Forms.Timer _spinTimer = new() { Interval = 16 };
    float _spinAngle;

    Tab? ActiveTab => _active >= 0 && _active < _tabs.Count ? _tabs[_active] : null;

    public int S(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    float Sf(float v) => v * DeviceDpi / 96f;

    bool Horizontal => Store.Settings.TabLayout == "arriba";
    bool VCollapsed => Store.Settings.VerticalCollapsed;
    bool ChromeHidden => _fullscreen || (Store.Settings.Compact && !_compactReveal);

    public MainForm(string? startUrl, bool isPrivate = false, Session? restore = null)
    {
        Program.Trace("ctor: inicio");
        _startUrl = startUrl;
        IsPrivate = isPrivate;
        _restore = restore;
        Theme.Apply();
        Text = isPrivate ? "Jet — ventana privada" : "Jet";
        Icon = _appIcon ??= Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Theme.Content;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(S(520), S(320));
        KeyPreview = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        PlaceWindow();

        _url = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Visible = false, TabStop = false };
        _url.KeyDown += Url_KeyDown;
        _url.TextChanged += Url_TextChanged;
        _url.LostFocus += (_, _) => { if (_editing && !_url.Focused) EndEdit(); };
        Controls.Add(_url);

        _spinTimer.Tick += (_, _) => { _spinAngle = (_spinAngle + 9) % 360; InvalidateSpinners(); };
        Program.WindowOpened();
        FormClosed += (_, _) => Program.WindowClosed();
        ApplyDensity();
        CreateFonts();
        BuildShortcutMap();
        Program.Trace("ctor: fin");
    }

    void ApplyDensity()
    {
        (StripH, ToolbarH, BtnSize, TabH, BarH) = Store.Settings.Density switch
        {
            "compacta" => (34, 38, 30, 28, 26),
            "amplia" => (48, 52, 38, 36, 32),
            _ => (42, 44, 34, 32, 30),
        };
    }

    bool _wasMaximized;
    static Icon? _appIcon;
    static string? _family;
    static string ResolveFamily()
    {
        var wanted = Store.Settings.UiFont;
        if (!string.IsNullOrWhiteSpace(wanted))
        {
            using var f = new Font(wanted, 10f);
            if (string.Equals(f.Name, wanted, StringComparison.OrdinalIgnoreCase)) return f.Name;
        }
        using var probe = new Font("Segoe UI Variable Text", 10f);
        return probe.Name == "Segoe UI Variable Text" ? probe.Name : "Segoe UI";
    }

    string _fontKey = "";

    void CreateFonts()
    {
        var family = _family ??= ResolveFamily();
        // Solo si cambia la familia o la escala: un control con una fuente "igual" se quedaría con la
        // vieja ya liberada (Windows Forms no sustituye fuentes equivalentes).
        var key = family + "|" + DeviceDpi;
        if (key == _fontKey) return;
        _fontKey = key;
        _fTab?.Dispose(); _fUrl?.Dispose(); _fBadge?.Dispose(); _fSmall?.Dispose(); _fGlyphS?.Dispose(); _fGlyph?.Dispose(); _fGlyph = null; _fPill?.Dispose(); _fPill = null;
        _fTab = new Font(family, Sf(12.5f), GraphicsUnit.Pixel);
        _fUrl = new Font(family, Sf(14f), GraphicsUnit.Pixel);
        _fSmall = new Font(family, Sf(12f), GraphicsUnit.Pixel);
        _fBadge = new Font("Segoe UI", Sf(9.5f), FontStyle.Bold, GraphicsUnit.Pixel);
        _fGlyphS = new Font(GlyphFont.FontFamily, Sf(12f), GraphicsUnit.Pixel);
        _fMenu = new Font(family, Sf(13), GraphicsUnit.Pixel); // un menú abierto conserva la anterior: la recoge el sistema
        _url.Font = _fUrl;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        CreateFonts();
        LayoutChrome();
        Invalidate();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Program.Trace("OnLoad");
        await InitBrowserAsync(); // arranca WebView2 mientras la ventana se pinta
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Program.Trace("ventana visible");
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // Minimizada: las vistas pasan a "ocultas". Chromium deja de dibujarlas, frena sus
        // temporizadores y, si suena un vídeo, deja de decodificar la imagen (el audio sigue).
        bool min = WindowState == FormWindowState.Minimized;
        if (!min) _wasMaximized = WindowState == FormWindowState.Maximized;
        foreach (var t in ShownTabs())
            if (t.Controller is { } ctl && ctl.IsVisible == min) ctl.IsVisible = !min;
        if (min && _openPanel != null && _panelViews.TryGetValue(_openPanel.Url, out var pv) && pv.ctl != null) pv.ctl.IsVisible = false;
        if (!min) LayoutChrome();
        UpdateSpinner();
        SessionChanged(); // el tamaño y la posición también se recuerdan
    }

    // ------------------------------------------------------------------ disposición

    void LayoutChrome()
    {
        if (_fTab == null || WindowState == FormWindowState.Minimized) return; // minimizada no hay nada que colocar
        var st = Store.Settings;
        int W = ClientSize.Width, H = ClientSize.Height;
        int top = 0, b = S(BtnSize);
        bool hidden = ChromeHidden;
        _rStrip = _rToolbar = _rBar = _rVTabs = _rPanelBar = _rPanel = Rectangle.Empty;
        _rMin = _rMax = _rClose = Rectangle.Empty;

        if (!hidden)
        {
            if (Horizontal)
            {
                _rStrip = new Rectangle(0, 0, W, S(StripH));
                _rClose = new Rectangle(W - S(WinBtnW), 0, S(WinBtnW), S(34));
                _rMax = new Rectangle(_rClose.X - S(WinBtnW), 0, S(WinBtnW), S(34));
                _rMin = new Rectangle(_rMax.X - S(WinBtnW), 0, S(WinBtnW), S(34));
                top = _rStrip.Bottom;
            }
            _rToolbar = new Rectangle(0, top, W, S(ToolbarH));
            top = _rToolbar.Bottom;
            if (BookmarkBarVisible) { _rBar = new Rectangle(0, top, W, S(BarH)); top = _rBar.Bottom; }
        }

        // Zona de contenido, a la que se restan pestañas verticales y panel lateral.
        int cl = 0, cr = W;
        if (!hidden && !Horizontal)
        {
            int vw = S(VCollapsed ? VTabCollapsedW : VTabW);
            _rVTabs = st.TabLayout == "derecha" ? new Rectangle(W - vw, top, vw, H - top) : new Rectangle(0, top, vw, H - top);
            if (st.TabLayout == "derecha") cr -= vw; else cl += vw;
        }
        if (!_fullscreen && PanelBarVisible && !hidden)
        {
            bool right = st.PanelSide != "izquierda";
            int pb = S(PanelBarW);
            _rPanelBar = right ? new Rectangle(cr - pb, top, pb, H - top) : new Rectangle(cl, top, pb, H - top);
            if (right) cr -= pb; else cl += pb;
            if (_openPanel != null)
            {
                int pw = Math.Min(S(st.PanelWidth), Math.Max(S(200), (cr - cl) / 2));
                _rPanel = right ? new Rectangle(cr - pw, top, pw, H - top) : new Rectangle(cl, top, pw, H - top);
                if (right) cr -= pw; else cl += pw;
            }
        }
        _rContent = new Rectangle(cl, top, Math.Max(0, cr - cl), Math.Max(0, H - top));

        LayoutToolbar(b);
        LayoutTabs();
        LayoutBookmarkBar();
        LayoutPanelBar();
        LayoutContent();
    }

    void LayoutToolbar(int b)
    {
        _tools.Clear();
        _rDark = Rectangle.Empty;
        if (_rToolbar.IsEmpty) { _rOmni = _rShield = _rMenu = _rExt = _rInstall = _rStar = _rReader = _rSiteInfo = Rectangle.Empty; _extButtons.Clear(); _url.Visible = false; return; }
        var st = Store.Settings;
        int cy = _rToolbar.Y + (_rToolbar.Height - b) / 2;
        int W = _rToolbar.Right;

        // A la derecha: botones de ventana (si las pestañas no van arriba) y el menú.
        int right = W;
        if (!Horizontal)
        {
            _rClose = new Rectangle(right - S(WinBtnW), _rToolbar.Y, S(WinBtnW), _rToolbar.Height);
            _rMax = new Rectangle(_rClose.X - S(WinBtnW), _rToolbar.Y, S(WinBtnW), _rToolbar.Height);
            _rMin = new Rectangle(_rMax.X - S(WinBtnW), _rToolbar.Y, S(WinBtnW), _rToolbar.Height);
            right = _rMin.X - S(6);
        }
        else right -= S(8);
        _rMenu = new Rectangle(right - b, cy, b, b);
        right = _rMenu.X - S(4);

        var order = st.Toolbar;
        string[] nav = ["atras", "adelante", "recargar", "inicio"];
        // Izquierda del omnibox: los de navegación en su orden.
        int x = S(8);
        foreach (var id in order.Where(o => nav.Contains(o)))
        {
            _tools.Add((id, new Rectangle(x, cy, b, b)));
            x += b + S(2);
        }
        int omniLeft = x + S(8);

        // Derecha del omnibox: el resto, de derecha a izquierda (orden visual = orden de la lista).
        var rest = order.Where(o => !nav.Contains(o)).ToList();
        if (_downloads.Count > 0 && !rest.Contains("descargas")) rest.Insert(0, "descargas"); // aparece solo cuando hay descargas
        _extButtons.Clear(); _rExt = Rectangle.Empty;
        for (int i = rest.Count - 1; i >= 0; i--)
        {
            var id = rest[i];
            if (id == "extensiones") { right = LayoutExtensionButtons(right, cy, b) - S(4); continue; }
            var r = new Rectangle(right - b, cy, b, b);
            _tools.Add((id, r));
            if (id == "oscuro") _rDark = r;
            right = r.X - S(4);
        }
        if (_rDark.IsEmpty) _rDark = _rMenu;

        _rOmni = new Rectangle(omniLeft, cy, Math.Max(S(120), right - S(6) - omniLeft), b);
        _rSiteInfo = new Rectangle(_rOmni.X + S(4), _rOmni.Y + (b - S(28)) / 2, S(30), S(28));
        _rShield = new Rectangle(_rOmni.Right - S(3) - S(30), _rOmni.Y + (b - S(30)) / 2, S(30), S(30));
        int ir = _rShield.X - S(2);
        var t = ActiveTab;
        bool web = t != null && !t.IsNewTab && !t.IsInternal && !IsPrivateBlank(t);
        _rStar = web ? new Rectangle(ir - S(30), _rShield.Y, S(30), S(30)) : Rectangle.Empty;
        if (web) ir = _rStar.X - S(2);
        _rReader = web && t!.Readerable ? new Rectangle(ir - S(30), _rShield.Y, S(30), S(30)) : Rectangle.Empty;
        if (!_rReader.IsEmpty) ir = _rReader.X - S(2);
        int urlRight = LayoutInstallPill(ir - S(2), _rOmni);

        int tbH = _url.PreferredHeight;
        _url.SetBounds(_rOmni.X + S(38), _rOmni.Y + (b - tbH) / 2 + 1, Math.Max(S(40), urlRight - S(6) - (_rOmni.X + S(38))), tbH);
        if (_editing) _url.Visible = true;
    }

    static bool IsPrivateBlank(Tab t) => t.Url.Length == 0;

    // ------------------------------------------------------------------ pintado

    Rectangle _clip; // lo que toca repintar: el resto ni se dibuja
    bool Dirty(RectangleF r) => _clip.IntersectsWith(Rectangle.Inflate(Rectangle.Round(r), S(4), S(4)));

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _clip = e.ClipRectangle;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        PaintContentBackground(g, e.ClipRectangle);
        if (_fullscreen) return;

        if (!_rStrip.IsEmpty && e.ClipRectangle.IntersectsWith(_rStrip))
        {
            PaintSurface(g, _rStrip, Theme.Frame, 0.80f);
            PaintStrip(g);
            PaintWindowButtons(g);
        }
        if (!_rToolbar.IsEmpty && e.ClipRectangle.IntersectsWith(_rToolbar))
        {
            PaintSurface(g, _rToolbar, Theme.Toolbar, 0.88f);
            PaintToolbar(g);
            if (!Horizontal) PaintWindowButtons(g);
        }
        if (!_rBar.IsEmpty && e.ClipRectangle.IntersectsWith(_rBar))
        {
            PaintSurface(g, _rBar, Theme.Toolbar, 0.88f);
            PaintBookmarkBar(g);
        }
        int chromeBottom = Math.Max(_rToolbar.Bottom, _rBar.Bottom);
        if (chromeBottom > 0)
            using (var lp = new Pen(Theme.Line)) g.DrawLine(lp, 0, chromeBottom - 1, ClientSize.Width, chromeBottom - 1);
        if (!_rVTabs.IsEmpty && e.ClipRectangle.IntersectsWith(_rVTabs))
        {
            PaintSurface(g, _rVTabs, Theme.Frame, 0.80f);
            PaintVerticalTabs(g);
        }
        if (!_rPanelBar.IsEmpty && e.ClipRectangle.IntersectsWith(_rPanelBar))
        {
            PaintSurface(g, _rPanelBar, Theme.Frame, 0.80f);
            PaintPanelBar(g);
        }
    }

    /// <summary>Fondo de una zona del marco: color sólido o, con Mica, el fondo de pantalla difuminado y teñido.</summary>
    void PaintSurface(Graphics g, Rectangle r, Color c, float alpha)
    {
        if (Store.Settings.Mica && !IsPrivate && PaintMica(g, r, c, alpha)) return;
        using var b = new SolidBrush(c);
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(b, r);
        g.SmoothingMode = old;
    }

    void PaintContentBackground(Graphics g, Rectangle clip)
    {
        var area = new Rectangle(_rContent.X, _rContent.Y, _rContent.Width, _rContent.Height);
        if (!_rPanel.IsEmpty) area = Rectangle.Union(area, _rPanel);
        if (!clip.IntersectsWith(area)) return;
        using (var cb = new SolidBrush(Theme.Content)) g.FillRectangle(cb, area);
        // Vista dividida: contorno de la pestaña con el foco.
        if (_tiles.Count > 1)
        {
            using var p = new Pen(Theme.Accent, Sf(2));
            foreach (var (tab, r) in _tiles)
                if (tab == ActiveTab) g.DrawRectangle(p, Rectangle.Inflate(r, S(1), S(1)));
        }
        if (!_rPanel.IsEmpty)
        {
            using var lp = new Pen(Theme.Line);
            int x = Store.Settings.PanelSide == "izquierda" ? _rPanel.Right : _rPanel.X - 1;
            g.DrawLine(lp, x, _rPanel.Y, x, _rPanel.Bottom);
        }
    }

    // ---------- pestañas arriba

    void PaintStrip(Graphics g)
    {
        PaintSpaceButton(g);
        var clip = g.Clip;
        if (_stripOverflow) g.SetClip(_rTabsClip, CombineMode.Intersect); // muchas pestañas: la tira se desplaza y no pisa los botones
        foreach (var (gid, r) in _groupChips) if (Dirty(r)) PaintGroupChip(g, gid, r);
        var vis = _visible;
        for (int i = 0; i < vis.Count; i++)
        {
            var t = vis[i];
            if (t == ActiveTab || t.Bounds.Width <= 0 || !Dirty(t.Bounds)) continue;
            PaintTab(g, t, vis.Count > i + 1 ? vis[i + 1] : null);
        }
        if (ActiveTab is { } a && a.Bounds.Width > 0 && vis.Contains(a) && (_draggingTab || Dirty(a.Bounds))) PaintTab(g, a, null); // la activa encima (por si se arrastra)
        g.Clip = clip;

        var nb = _rNewTab;
        if (_hover.Kind == HitKind.NewTab) FillRound(g, nb, Theme.Hover, nb.Height / 2f);
        Icons.Plus(g, Inset(nb, S(5)), Theme.Icon);
        if (IsPrivate) PaintPrivateBadge(g, new Rectangle(_rMin.X - S(92), S(8), S(84), S(24)));
    }

    void PaintPrivateBadge(Graphics g, Rectangle r)
    {
        using (var gp = Icons.RoundRect(r, r.Height / 2f)) using (var b = new SolidBrush(Color.FromArgb(70, 140, 100, 220))) g.FillPath(b, gp);
        TextRenderer.DrawText(g, "Privada", _fSmall, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    void PaintTab(Graphics g, Tab t, Tab? next)
    {
        int i = _tabs.IndexOf(t);
        var r = t.Bounds;
        if (_draggingTab && t == ActiveTab && !float.IsNaN(t.AnimX)) r.X = t.AnimX;
        bool active = t == ActiveTab || (_tiles.Count > 1 && _tiles.Any(x => x.tab == t));
        bool hover = _hover.Index == i && _hover.Kind is HitKind.Tab or HitKind.TabClose or HitKind.TabAudio;
        float rad = Sf(Math.Min(Store.Settings.Radius, 12));
        if (active || hover)
        {
            using var gp = Icons.RoundRect(r, rad);
            using var b = new SolidBrush(active ? Theme.TabActive : Theme.TabHover);
            g.FillPath(b, gp);
        }
        else if (next != null && next != ActiveTab && !t.Pinned)
        {
            using var sp = new Pen(Theme.Separator, Math.Max(1, Sf(1)));
            float sx = r.Right + Sf(1);
            g.DrawLine(sp, sx, r.Y + Sf(9), sx, r.Bottom - Sf(9));
        }
        if (t.GroupId != 0 && _groups.FirstOrDefault(x => x.Id == t.GroupId) is { } grp)
        {
            using var gpen = new Pen(Theme.GroupColors[grp.Color % Theme.GroupColors.Length], Sf(2.2f));
            g.DrawLine(gpen, r.X + Sf(6), r.Bottom + Sf(1.5f), r.Right - Sf(6), r.Bottom + Sf(1.5f));
        }
        if (t.SplitId != 0)
        {
            using var sp = new Pen(Color.FromArgb(150, Theme.Accent), Sf(1.2f));
            using var gp = Icons.RoundRect(RectangleF.Inflate(r, -Sf(1), -Sf(1)), rad);
            g.DrawPath(sp, gp);
        }

        bool narrow = t.Pinned || r.Width < Sf(64);
        bool showClose = !t.Pinned && (active || hover) && r.Width >= Sf(56);
        var iconR = new RectangleF(narrow && !showClose ? r.X + (r.Width - Sf(16)) / 2 : r.X + Sf(10), r.Y + (r.Height - Sf(16)) / 2, Sf(16), Sf(16));
        PaintTabIcon(g, t, iconR);

        float textX = iconR.Right + Sf(8);
        float textR = r.Right - (showClose ? Sf(30) : Sf(10));
        if ((t.Audible || t.Muted) && !t.Pinned)
        {
            var ar = AudioRect(t);
            if (ar.Width > 0)
            {
                if (_hover.Kind == HitKind.TabAudio && _hover.Index == i) FillRound(g, Rectangle.Round(ar), Theme.Hover, ar.Height / 2);
                Icons.Speaker(g, Inflate(ar, -Sf(2)), Theme.Icon, t.Muted);
                textR = ar.X - Sf(4);
            }
        }
        if (!narrow && textR > textX + Sf(8))
        {
            var tr = Rectangle.Round(new RectangleF(textX, r.Y, textR - textX, r.Height));
            TextRenderer.DrawText(g, t.Title, _fTab, tr, active ? Theme.Text : Theme.Mix(Theme.Text, Theme.Frame, 0.18),
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
        if (showClose)
        {
            var cr = CloseRect(t);
            if (_hover.Kind == HitKind.TabClose && _hover.Index == i) FillRound(g, Rectangle.Round(cr), Theme.Pressed, cr.Height / 2);
            Icons.Cross(g, Inflate(cr, -Sf(3)), Theme.Icon, 1.7f);
        }
    }

    void PaintTabIcon(Graphics g, Tab t, RectangleF iconR)
    {
        if (t.Loading && !t.IsNewTab) Icons.Spinner(g, iconR, Theme.Accent, _spinAngle);
        else if (t.Favicon != null)
        {
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(t.Favicon, iconR);
            g.InterpolationMode = old;
        }
        else if (t.IsNewTab) Icons.Logo(g, iconR);
        else if (SavedIcon(t.Host) is { } saved) g.DrawImage(saved, iconR); // dormida desde la sesión anterior
        else Icons.Globe(g, iconR, Theme.TextDim);
        if (t.Pinned && (t.Audible || t.Muted))
            Icons.Speaker(g, new RectangleF(iconR.Right - Sf(6), iconR.Bottom - Sf(6), Sf(9), Sf(9)), Theme.Icon, t.Muted);
    }

    void PaintGroupChip(Graphics g, int gid, Rectangle r)
    {
        var grp = _groups.FirstOrDefault(x => x.Id == gid);
        if (grp == null) return;
        var c = Theme.GroupColors[grp.Color % Theme.GroupColors.Length];
        using (var gp = Icons.RoundRect(r, Sf(7)))
        {
            using var b = new SolidBrush(grp.Name.Length == 0 ? c : Color.FromArgb(Theme.IsDark ? 60 : 50, c));
            g.FillPath(b, gp);
        }
        if (grp.Name.Length > 0)
            TextRenderer.DrawText(g, grp.Name, _fSmall, r, Theme.IsDark ? Theme.Mix(c, Color.White, 0.35) : Theme.Mix(c, Color.Black, 0.45),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    void PaintSpaceButton(Graphics g)
    {
        if (_rSpaceBtn.IsEmpty) return;
        var sp = CurrentSpace;
        if (_hover.Kind == HitKind.Space && _hover.Index == -1) FillRound(g, _rSpaceBtn, Theme.Hover, S(8));
        var c = Theme.GroupColors[sp.Color % Theme.GroupColors.Length];
        var dot = new Rectangle(_rSpaceBtn.X + (_rSpaceBtn.Width - S(22)) / 2, _rSpaceBtn.Y + (_rSpaceBtn.Height - S(22)) / 2, S(22), S(22));
        using (var b = new SolidBrush(Color.FromArgb(Theme.IsDark ? 70 : 60, c))) g.FillEllipse(b, dot);
        var icon = sp.Icon.Length > 0 ? sp.Icon : sp.Name.Length > 0 ? sp.Name[..1].ToUpperInvariant() : "·";
        TextRenderer.DrawText(g, icon, _fSmall, dot, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    RectangleF CloseRect(Tab t) => Horizontal
        ? new(t.Bounds.Right - Sf(26), t.Bounds.Y + (t.Bounds.Height - Sf(20)) / 2, Sf(20), Sf(20))
        : new(t.Bounds.Right - Sf(28), t.Bounds.Y + (t.Bounds.Height - Sf(20)) / 2, Sf(20), Sf(20));

    RectangleF AudioRect(Tab t)
    {
        if (!(t.Audible || t.Muted) || t.Pinned || t.Bounds.Width < Sf(84)) return RectangleF.Empty;
        int i = _tabs.IndexOf(t);
        bool showClose = t == ActiveTab || _hover.Index == i;
        float right = showClose ? t.Bounds.Right - Sf(30) : t.Bounds.Right - Sf(8);
        return new RectangleF(right - Sf(20), t.Bounds.Y + (t.Bounds.Height - Sf(20)) / 2, Sf(20), Sf(20));
    }

    // ---------- pestañas verticales

    void PaintVerticalTabs(Graphics g)
    {
        var old = g.Clip;
        g.SetClip(new Rectangle(_rVTabs.X, _rVTabs.Y, _rVTabs.Width, Math.Max(0, _rVToggle.Y - S(4) - _rVTabs.Y)));
        PaintSpaceButton(g);
        foreach (var (gid, r) in _groupChips) PaintGroupRow(g, gid, r);
        foreach (var t in _visible)
        {
            if (t.Bounds.Height <= 0 || !(Dirty(t.Bounds) || (_draggingTab && t == ActiveTab))) continue;
            PaintVTab(g, t);
        }
        // "+ Nueva pestaña"
        if (!_rNewTab.IsEmpty)
        {
            if (_hover.Kind == HitKind.NewTab) FillRound(g, _rNewTab, Theme.Hover, Sf(Math.Min(Store.Settings.Radius, 12)));
            var pr = new RectangleF(_rNewTab.X + (VCollapsed ? (_rNewTab.Width - Sf(16)) / 2 : Sf(12)), _rNewTab.Y + (_rNewTab.Height - Sf(16)) / 2, Sf(16), Sf(16));
            Icons.Plus(g, pr, Theme.Icon);
            if (!VCollapsed)
                TextRenderer.DrawText(g, "Nueva pestaña", _fTab, new Rectangle((int)(pr.Right + Sf(10)), _rNewTab.Y, _rNewTab.Right - (int)(pr.Right + Sf(10)), _rNewTab.Height), Theme.TextDim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        g.Clip = old;
        // Plegar / desplegar
        if (_hover.Kind == HitKind.VToggle) FillRound(g, _rVToggle, Theme.Hover, S(8));
        TextRenderer.DrawText(g, (Store.Settings.TabLayout == "derecha") == VCollapsed ? G.ChevronRight : G.ChevronLeft, _fGlyphS, _rVToggle, Theme.TextDim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (IsPrivate && !VCollapsed) PaintPrivateBadge(g, new Rectangle(_rVTabs.X + S(10), _rVToggle.Y + S(4), S(84), S(24)));
    }

    void PaintVTab(Graphics g, Tab t)
    {
        int i = _tabs.IndexOf(t);
        var r = t.Bounds;
        if (_draggingTab && t == ActiveTab && !float.IsNaN(t.AnimX)) r.Y = t.AnimX;
        bool active = t == ActiveTab || (_tiles.Count > 1 && _tiles.Any(x => x.tab == t));
        bool hover = _hover.Index == i && _hover.Kind is HitKind.Tab or HitKind.TabClose or HitKind.TabAudio;
        float rad = Sf(Math.Min(Store.Settings.Radius, 12));
        if (active || hover)
        {
            using var gp = Icons.RoundRect(r, rad);
            using var b = new SolidBrush(active ? Theme.TabActive : Theme.TabHover);
            g.FillPath(b, gp);
        }
        if (t.GroupId != 0 && !t.Pinned && _groups.FirstOrDefault(x => x.Id == t.GroupId) is { } grp)
        {
            using var gb = new SolidBrush(Theme.GroupColors[grp.Color % Theme.GroupColors.Length]);
            g.FillRectangle(gb, r.X + Sf(2), r.Y + Sf(8), Sf(2.5f), r.Height - Sf(16));
        }
        if (t.SplitId != 0)
        {
            using var sp = new Pen(Color.FromArgb(150, Theme.Accent), Sf(1.2f));
            using var gp = Icons.RoundRect(RectangleF.Inflate(r, -Sf(1), -Sf(1)), rad);
            g.DrawPath(sp, gp);
        }
        bool iconOnly = t.Pinned || VCollapsed;
        var iconR = iconOnly
            ? new RectangleF(r.X + (r.Width - Sf(16)) / 2, r.Y + (r.Height - Sf(16)) / 2, Sf(16), Sf(16))
            : new RectangleF(r.X + Sf(12), r.Y + (r.Height - Sf(16)) / 2, Sf(16), Sf(16));
        PaintTabIcon(g, t, iconR);
        if (iconOnly) return;

        // Árbol: triángulo para plegar las hijas
        if (Store.Settings.TreeTabs && HasTreeChildren(t))
        {
            var tri = new Rectangle((int)(r.X - Sf(14)), (int)r.Y, S(14), (int)r.Height);
            TextRenderer.DrawText(g, t.TreeCollapsed ? G.ChevronRight : G.ChevronDown, _fGlyphS, tri, Theme.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        bool showClose = active || hover;
        float textX = iconR.Right + Sf(10);
        float textR = r.Right - (showClose ? Sf(32) : Sf(10));
        var ar = AudioRect(t);
        if (ar.Width > 0)
        {
            if (_hover.Kind == HitKind.TabAudio && _hover.Index == i) FillRound(g, Rectangle.Round(ar), Theme.Hover, ar.Height / 2);
            Icons.Speaker(g, Inflate(ar, -Sf(2)), Theme.Icon, t.Muted);
            textR = ar.X - Sf(4);
        }
        var tr = Rectangle.Round(new RectangleF(textX, r.Y, Math.Max(0, textR - textX), r.Height));
        TextRenderer.DrawText(g, t.Title, _fTab, tr, active ? Theme.Text : Theme.Mix(Theme.Text, Theme.Frame, 0.18),
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (showClose)
        {
            var cr = CloseRect(t);
            if (_hover.Kind == HitKind.TabClose && _hover.Index == i) FillRound(g, Rectangle.Round(cr), Theme.Pressed, cr.Height / 2);
            Icons.Cross(g, Inflate(cr, -Sf(3)), Theme.Icon, 1.7f);
        }
    }

    void PaintGroupRow(Graphics g, int gid, Rectangle r)
    {
        var grp = _groups.FirstOrDefault(x => x.Id == gid);
        if (grp == null) return;
        var c = Theme.GroupColors[grp.Color % Theme.GroupColors.Length];
        if (_hover.Kind == HitKind.Group && _hover.Index == gid) FillRound(g, r, Theme.Hover, S(8));
        var dot = new RectangleF(r.X + (VCollapsed ? (r.Width - Sf(10)) / 2 : Sf(14)), r.Y + (r.Height - Sf(10)) / 2, Sf(10), Sf(10));
        using (var b = new SolidBrush(c)) g.FillEllipse(b, dot);
        if (VCollapsed) return;
        var tr = new Rectangle((int)(dot.Right + Sf(10)), r.Y, r.Right - (int)(dot.Right + Sf(10)) - S(24), r.Height);
        TextRenderer.DrawText(g, grp.Name.Length > 0 ? grp.Name : "Grupo", _fSmall, tr, Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, grp.Collapsed ? G.ChevronRight : G.ChevronDown, _fGlyphS, new Rectangle(r.Right - S(24), r.Y, S(20), r.Height), Theme.TextDim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    // ---------- botones de ventana

    void PaintWindowButtons(Graphics g)
    {
        if (_rClose.IsEmpty) return;
        var ic = Theme.Icon;
        var maxHover = _hover.Kind == HitKind.Max || _maxBtnNcHover;
        if (_hover.Kind == HitKind.Min) Fill(g, _rMin, Theme.Hover);
        if (maxHover) Fill(g, _rMax, _maxBtnNcPressed ? Theme.Pressed : Theme.Hover);
        if (_hover.Kind == HitKind.Close) Fill(g, _rClose, Theme.CloseHover);
        RectangleF C(Rectangle r) => new(r.X + (r.Width - Sf(20)) / 2f, r.Y + (r.Height - Sf(20)) / 2f, Sf(20), Sf(20));
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        Icons.WinMinimize(g, C(_rMin), ic);
        Icons.WinMaximize(g, C(_rMax), ic, IsMaximized);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Icons.WinClose(g, C(_rClose), _hover.Kind == HitKind.Close ? Color.White : ic);
        g.SmoothingMode = old;
    }

    // ---------- barra de herramientas

    void PaintToolbar(Graphics g)
    {
        var t = ActiveTab;
        for (int i = 0; i < _tools.Count; i++) PaintTool(g, i, t);

        // Omnibox
        bool omniHover = _hover.Kind is HitKind.Omnibox or HitKind.Shield or HitKind.Star or HitKind.Reader or HitKind.SiteInfo;
        var omniColor = _editing ? Theme.Omnibox : omniHover ? Theme.OmniboxHover : Theme.Omnibox;
        float orad = Math.Min(_rOmni.Height / 2f, Sf(Store.Settings.Radius * 2 + 2));
        using (var gp = Icons.RoundRect(_rOmni, orad))
        {
            using var b = new SolidBrush(omniColor);
            g.FillPath(b, gp);
            if (_editing)
            {
                using var p = new Pen(Theme.Accent, Sf(1.6f));
                g.DrawPath(p, gp);
            }
        }
        _url.BackColor = omniColor;
        _url.ForeColor = Theme.Text;
        if (_hover.Kind == HitKind.SiteInfo && !_editing) FillRound(g, _rSiteInfo, Theme.Hover, _rSiteInfo.Height / 2f);
        var ir = new RectangleF(_rOmni.X + Sf(12), _rOmni.Y + (_rOmni.Height - Sf(18)) / 2, Sf(18), Sf(18));
        if (_editing || t == null || t.IsNewTab) Icons.Search(g, ir, Theme.TextDim);
        else if (t.Url.StartsWith("https://", StringComparison.Ordinal)) Icons.Lock(g, ir, Theme.TextDim);
        else Icons.Info(g, ir, Theme.TextDim);

        if (!_editing)
        {
            var textR = new Rectangle(_url.Left, _rOmni.Y, _url.Width, _rOmni.Height);
            const TextFormatFlags F = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (t == null || t.IsNewTab)
                TextRenderer.DrawText(g, $"Busca con {SearchName} o escribe una dirección", _fUrl, textR, Theme.TextDim, F | TextFormatFlags.EndEllipsis);
            else
            {
                var (host, rest) = SplitUrl(t.Url);
                var hs = TextRenderer.MeasureText(g, host, _fUrl, textR.Size, F);
                TextRenderer.DrawText(g, host, _fUrl, textR, Theme.Text, F | TextFormatFlags.EndEllipsis);
                if (hs.Width < textR.Width && rest.Length > 0)
                {
                    var rr = new Rectangle(textR.X + hs.Width, textR.Y, textR.Width - hs.Width, textR.Height);
                    TextRenderer.DrawText(g, rest, _fUrl, rr, Theme.TextDim, F | TextFormatFlags.EndEllipsis);
                }
            }
        }

        // Lector y marcador (dentro del omnibox)
        if (!_rReader.IsEmpty)
        {
            if (_hover.Kind == HitKind.Reader) FillRound(g, _rReader, Theme.Hover, _rReader.Height / 2f);
            Glyph(g, G.Reading, _rReader, _readerOn.Contains(t!) ? Theme.Accent : Theme.Icon);
        }
        if (!_rStar.IsEmpty)
        {
            if (_hover.Kind == HitKind.Star) FillRound(g, _rStar, Theme.Hover, _rStar.Height / 2f);
            bool saved = t != null && Store.IsBookmarked(t.Url);
            Glyph(g, saved ? G.StarFill : G.Star, _rStar, saved ? Theme.Accent : Theme.Icon);
        }

        // Escudos
        bool shieldsOn = t != null && !t.ShieldsOff && !t.IsNewTab;
        if (_hover.Kind == HitKind.Shield) FillRound(g, _rShield, Theme.Hover, _rShield.Height / 2f);
        var sr = new RectangleF(_rShield.X + (_rShield.Width - Sf(20)) / 2f, _rShield.Y + (_rShield.Height - Sf(20)) / 2f, Sf(20), Sf(20));
        Icons.Shield(g, sr, t == null || t.IsNewTab || shieldsOn);
        if (shieldsOn && t!.Blocked > 0)
        {
            var txt = t.Blocked > 99 ? "99+" : t.Blocked.ToString();
            var size = TextRenderer.MeasureText(txt, _fBadge, Size.Empty, TextFormatFlags.NoPadding);
            float bw = Math.Max(Sf(14), size.Width + Sf(6)), bh = Sf(13);
            var br = new RectangleF(_rShield.Right - bw + Sf(1), _rShield.Bottom - bh - Sf(1), bw, bh);
            using var gp = Icons.RoundRect(br, bh / 2);
            using var bb = new SolidBrush(Color.FromArgb(70, 72, 80));
            g.FillPath(bb, gp);
            TextRenderer.DrawText(g, txt, _fBadge, Rectangle.Round(br), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        PaintInstallPill(g);
        if (!_rExt.IsEmpty) PaintExtensionButtons(g);
        ToolButton(g, _rMenu, HitKind.Menu, true, (gg, r, c) => Icons.Menu(gg, r, c));
    }

    void PaintTool(Graphics g, int i, Tab? t)
    {
        var (id, r) = _tools[i];
        bool enabled = id switch
        {
            "atras" => t?.Core?.CanGoBack == true,
            "adelante" => t?.Core?.CanGoForward == true,
            _ => true,
        };
        bool hover = _hover.Kind == HitKind.Tool && _hover.Index == i;
        bool on = id switch
        {
            "panel" => _openPanel != null,
            "notas" => _openPanel?.Url == NotesUrl,
            "dividir" => t?.SplitId != 0,
            _ => false,
        };
        if (enabled && (hover || on)) FillRound(g, r, hover && _pressed.Kind == HitKind.Tool ? Theme.Pressed : Theme.Hover, r.Height / 2f);
        var c = enabled ? (on ? Theme.Accent : Theme.Icon) : Theme.IconDisabled;
        switch (id)
        {
            case "atras": Icons.Back(g, Inset(r, S(7)), c); break;
            case "adelante": Icons.Forward(g, Inset(r, S(7)), c); break;
            case "recargar":
                if (t?.Loading == true && !t.IsNewTab) Icons.Cross(g, Inset(r, S(7)), c); else Icons.Reload(g, Inset(r, S(7)), c);
                break;
            case "oscuro":
                bool darkOn = Store.Settings.Dark && !(t != null && Store.Settings.DarkOff.Contains(Adblock.SiteOf(t.Host)));
                Icons.Moon(g, Inset(r, S(7)), darkOn ? Color.FromArgb(255, 205, 96) : Theme.Icon, darkOn);
                break;
            case "descargas": PaintDownloadsButton(g, r); break;
            default:
                Glyph(g, id switch
                {
                    "inicio" => G.Home, "captura" => G.Camera, "dividir" => G.Tiles, "panel" => G.Pane, "pip" => G.Pip,
                    "notas" => G.Note, "paleta" => G.Bolt, _ => "?",
                }, r, c);
                break;
        }
    }

    void Glyph(Graphics g, string glyph, Rectangle r, Color c) =>
        TextRenderer.DrawText(g, glyph, GlyphFont, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

    string SearchName => Store.Settings.Search switch { "google" => "Google", "ddg" => "DuckDuckGo", "bing" => "Bing", _ => "Brave Search" };

    static (string host, string rest) SplitUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
            return (url, "");
        if (u.Host == "jet.local")
        {
            var page = Path.GetFileNameWithoutExtension(u.AbsolutePath);
            return ("jet://" + page, "");
        }
        var host = u.Host.StartsWith("www.", StringComparison.Ordinal) ? u.Host[4..] : u.Host;
        if (!u.IsDefaultPort) host += ":" + u.Port;
        var rest = u.PathAndQuery + u.Fragment;
        if (rest == "/") rest = "";
        if (u.Scheme == "http") host = "http://" + host;
        return (host, Uri.UnescapeDataString(rest));
    }

    void ToolButton(Graphics g, Rectangle r, HitKind kind, bool enabled, Action<Graphics, RectangleF, Color> draw)
    {
        if (enabled && _hover.Kind == kind)
            FillRound(g, r, _pressed.Kind == kind ? Theme.Pressed : Theme.Hover, r.Height / 2f);
        draw(g, Inset(r, S(7)), enabled ? Theme.Icon : Theme.IconDisabled);
    }

    static RectangleF Inset(Rectangle r, int d) => new(r.X + d, r.Y + d, r.Width - 2 * d, r.Height - 2 * d);
    static RectangleF Inflate(RectangleF r, float d) { r.Inflate(d, d); return r; }

    static void Fill(Graphics g, Rectangle r, Color c)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        using var b = new SolidBrush(c);
        g.FillRectangle(b, r);
        g.SmoothingMode = old;
    }

    static void FillRound(Graphics g, Rectangle r, Color c, float radius)
    {
        using var gp = Icons.RoundRect(r, radius);
        using var b = new SolidBrush(c);
        g.FillPath(b, gp);
    }

    void InvalidateChrome()
    {
        if (_fullscreen) return;
        foreach (var r in new[] { _rStrip, _rToolbar, _rBar, _rVTabs, _rPanelBar })
            if (!r.IsEmpty) Invalidate(r);
    }
    /// <summary>Solo los iconos que giran, no toda la tira.</summary>
    void InvalidateSpinners()
    {
        int m = S(34);
        foreach (var t in _visible)
        {
            if (!t.Loading || t.IsNewTab || t.Bounds.IsEmpty) continue;
            var r = Rectangle.Round(t.Bounds);
            if (!t.Pinned && r.Width >= S(64)) r.Width = m;
            Invalidate(r);
        }
    }
    void InvalidateTabs() { if (!_rStrip.IsEmpty) Invalidate(_rStrip); if (!_rVTabs.IsEmpty) Invalidate(_rVTabs); }
    void InvalidateToolbar() { if (!_rToolbar.IsEmpty) Invalidate(_rToolbar); }

    // ------------------------------------------------------------------ ratón

    Hit HitTest(Point p)
    {
        if (_fullscreen) return default;
        if (_rStrip.Contains(p))
        {
            if (_rClose.Contains(p)) return new(HitKind.Close);
            if (_rMax.Contains(p)) return new(HitKind.Max);
            if (_rMin.Contains(p)) return new(HitKind.Min);
            if (_rNewTab.Contains(p)) return new(HitKind.NewTab);
            if (_rSpaceBtn.Contains(p)) return new(HitKind.Space, -1);
            foreach (var (gid, r) in _groupChips) if (r.Contains(p) && (!_stripOverflow || _rTabsClip.Contains(p))) return new(HitKind.Group, gid);
            var th = HitTabs(p);
            return th.Kind != HitKind.None ? th : new(HitKind.Caption);
        }
        if (_rVTabs.Contains(p))
        {
            if (_rVToggle.Contains(p)) return new(HitKind.VToggle);
            if (p.Y >= _rVToggle.Y - S(4)) return new(HitKind.VScroll); // zona del botón de plegar
            if (_rSpaceBtn.Contains(p)) return new(HitKind.Space, -1);
            if (_rNewTab.Contains(p)) return new(HitKind.NewTab);
            foreach (var (gid, r) in _groupChips) if (r.Contains(p)) return new(HitKind.Group, gid);
            var th = HitTabs(p);
            return th.Kind != HitKind.None ? th : new(HitKind.VScroll);
        }
        if (_rToolbar.Contains(p))
        {
            if (_rClose.Contains(p)) return new(HitKind.Close);
            if (_rMax.Contains(p)) return new(HitKind.Max);
            if (_rMin.Contains(p)) return new(HitKind.Min);
            for (int i = 0; i < _tools.Count; i++) if (_tools[i].r.Contains(p)) return new(HitKind.Tool, i);
            if (_rShield.Contains(p)) return new(HitKind.Shield);
            if (_rStar.Contains(p)) return new(HitKind.Star);
            if (_rReader.Contains(p)) return new(HitKind.Reader);
            if (_storeId != null && _rInstall.Contains(p)) return new(HitKind.Install);
            if (_rSiteInfo.Contains(p) && !_editing && ActiveTab is { IsNewTab: false }) return new(HitKind.SiteInfo);
            if (_rExt.Contains(p)) return new(HitKind.Ext);
            for (int i = 0; i < _extButtons.Count; i++)
                if (_extButtons[i].rect.Contains(p)) return new(HitKind.ExtIcon, i);
            if (_rOmni.Contains(p)) return new(HitKind.Omnibox);
            if (_rMenu.Contains(p)) return new(HitKind.Menu);
            return new(HitKind.Caption);
        }
        if (_rBar.Contains(p))
        {
            if (_rBarMore.Contains(p)) return new(HitKind.BookmarkMore);
            for (int i = 0; i < _barItems.Count; i++) if (_barItems[i].r.Contains(p)) return new(HitKind.Bookmark, i);
            return default;
        }
        if (_rPanelBar.Contains(p))
        {
            for (int i = 0; i < _panelIcons.Count; i++) if (_panelIcons[i].r.Contains(p)) return new(HitKind.PanelIcon, i);
            return default;
        }
        if (!_rPanel.IsEmpty)
        {
            int edge = Store.Settings.PanelSide == "izquierda" ? _rPanel.Right : _rPanel.X;
            if (Math.Abs(p.X - edge) <= S(4) && p.Y >= _rPanel.Y) return new(HitKind.PanelEdge);
        }
        for (int i = 0; i < _dividers.Count; i++) if (_dividers[i].Contains(p)) return new(HitKind.SplitDivider, i);
        return default;
    }

    Hit HitTabs(Point p)
    {
        if (Horizontal && _stripOverflow && !_rTabsClip.Contains(p)) return default;
        foreach (var t in _visible)
        {
            if (!t.Bounds.Contains(p)) continue;
            int i = _tabs.IndexOf(t);
            bool iconOnly = t.Pinned || (!Horizontal && VCollapsed);
            bool showClose = !iconOnly && (t == ActiveTab || _hover.Index == i) && t.Bounds.Width >= Sf(56);
            if (showClose && CloseRect(t).Contains(p)) return new(HitKind.TabClose, i);
            var ar = AudioRect(t);
            if (!iconOnly && ar.Width > 0 && ar.Contains(p)) return new(HitKind.TabAudio, i);
            return new(HitKind.Tab, i);
        }
        return default;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed.Kind == HitKind.Tab && e.Button == MouseButtons.Left)
        {
            int delta = Horizontal ? e.X - _pressPt.X : e.Y - _pressPt.Y;
            if (!_draggingTab && Math.Abs(delta) > S(6)) _draggingTab = true;
            if (_draggingTab) { DragTab(Horizontal ? e.X : e.Y); return; }
        }
        if (_pressed.Kind == HitKind.PanelEdge && e.Button == MouseButtons.Left) { DragPanelEdge(e.X); return; }
        if (_pressed.Kind == HitKind.SplitDivider && e.Button == MouseButtons.Left) { DragDivider(_pressed.Index, e.X); return; }

        var h = HitTest(e.Location);
        if (_maxBtnNcHover) { _maxBtnNcHover = false; InvalidateChrome(); }
        if (h != _hover)
        {
            _hover = h;
            Cursor = h.Kind switch
            {
                HitKind.Omnibox when !_editing => Cursors.IBeam,
                HitKind.PanelEdge or HitKind.SplitDivider => Cursors.SizeWE,
                _ => Cursors.Default,
            };
            InvalidateChrome();
            OnHoverChanged(h);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover.Kind != HitKind.None) { _hover = default; InvalidateChrome(); OnHoverChanged(default); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_rVTabs.Contains(e.Location))
        {
            int max = Math.Max(0, _vContentH - _rVTabs.Height + S(60));
            _vScroll = Math.Clamp(_vScroll - Math.Sign(e.Delta) * S(48), 0, max);
            LayoutTabs();
            InvalidateTabs();
        }
        else if (_rStrip.Contains(e.Location) && _visible.Count > 1)
        {
            int idx = _visible.IndexOf(ActiveTab!);
            int next = Math.Clamp(idx - Math.Sign(e.Delta), 0, _visible.Count - 1);
            if (next != idx) ActivateTab(_tabs.IndexOf(_visible[next]));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        HideTabPreview();
        var h = HitTest(e.Location);
        _pressPt = e.Location;
        _swallowClick = Environment.TickCount64 - _overlayClosedAt < 300 ? h : default;
        if (e.Button == MouseButtons.Middle)
        {
            if (h.Kind is HitKind.Tab or HitKind.TabClose or HitKind.TabAudio) CloseTab(h.Index);
            else if (h.Kind == HitKind.Bookmark) OpenBookmarkItem(h.Index, newTab: true);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        _pressed = h;
        if (h.Kind == HitKind.Tab)
        {
            var t = _tabs[h.Index];
            // Árbol: clic en el triángulo pliega/despliega las hijas
            if (!Horizontal && Store.Settings.TreeTabs && !t.Pinned && HasTreeChildren(t) && e.X < t.Bounds.X + Sf(2) && e.X >= t.Bounds.X - Sf(14))
            {
                t.TreeCollapsed = !t.TreeCollapsed;
                _pressed = default;
                LayoutTabs(); InvalidateTabs();
                return;
            }
            ActivateTab(h.Index);
            t.AnimX = Horizontal ? t.Bounds.X : t.Bounds.Y;
        }
        else if (h.Kind == HitKind.Omnibox) BeginEdit(selectAll: true);
        InvalidateChrome();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var h = HitTest(e.Location);
        var p = _pressed;
        _pressed = default;
        if (_draggingTab)
        {
            _draggingTab = false;
            EndTabDrag();
            return;
        }
        if (p.Kind is HitKind.PanelEdge or HitKind.SplitDivider) { Store.SaveSettingsSoon(); return; }
        if (e.Button == MouseButtons.Right)
        {
            var at = PointToScreen(e.Location);
            switch (h.Kind)
            {
                case HitKind.ExtIcon when h.Index < _extButtons.Count: ShowExtensionMenu(_extButtons[h.Index].id, at); break;
                case HitKind.Tab or HitKind.TabClose or HitKind.TabAudio: ShowTabMenu(_tabs[h.Index], at); break;
                case HitKind.Group: ShowGroupMenu(h.Index, at); break;
                case HitKind.Space: ShowSpacesMenu(at); break;
                case HitKind.Bookmark: ShowBookmarkItemMenu(h.Index, at); break;
                case HitKind.PanelIcon: ShowPanelMenu(h.Index, at); break;
                case HitKind.Caption or HitKind.VScroll or HitKind.NewTab: ShowStripMenu(at); break;
            }
            return;
        }
        if (e.Button != MouseButtons.Left || h != p) { InvalidateChrome(); return; }
        if (_swallowClick.Kind != HitKind.None && h == _swallowClick) { _swallowClick = default; InvalidateChrome(); return; }
        switch (h.Kind)
        {
            case HitKind.Close: Close(); break;
            case HitKind.Max: ToggleMaximize(); break;
            case HitKind.Min: WindowState = FormWindowState.Minimized; break;
            case HitKind.NewTab: NewTab(null, true); break;
            case HitKind.TabClose: CloseTab(h.Index); break;
            case HitKind.TabAudio: ToggleMute(_tabs[h.Index]); break;
            case HitKind.Tool when h.Index < _tools.Count: RunTool(_tools[h.Index].id, _tools[h.Index].r); break;
            case HitKind.Shield: ShowShieldsPopup(); break;
            case HitKind.Star: ShowBookmarkPopup(); break;
            case HitKind.Reader: ToggleReader(); break;
            case HitKind.SiteInfo: ShowSiteInfoPopup(); break;
            case HitKind.Menu: ShowMainMenu(); break;
            case HitKind.Ext: ShowExtensionsPanel(); break;
            case HitKind.ExtIcon when h.Index < _extButtons.Count: OpenExtension(_extButtons[h.Index].id, _extButtons[h.Index].rect); break;
            case HitKind.Install: InstallFromStore(); break;
            case HitKind.Group: ToggleGroupCollapsed(h.Index); break;
            case HitKind.Space: ShowSpacesMenu(PointToScreen(new Point(_rSpaceBtn.Left, _rSpaceBtn.Bottom))); break;
            case HitKind.Bookmark: OpenBookmarkItem(h.Index, newTab: (ModifierKeys & Keys.Control) != 0); break;
            case HitKind.BookmarkMore: ShowBookmarkOverflow(); break;
            case HitKind.PanelIcon: TogglePanel(h.Index); break;
            case HitKind.VToggle:
                Store.Settings.VerticalCollapsed = !Store.Settings.VerticalCollapsed;
                Store.SaveSettingsSoon();
                LayoutChrome(); Invalidate();
                break;
        }
        InvalidateChrome();
    }

    void RunTool(string id, Rectangle r)
    {
        switch (id)
        {
            case "atras": ActiveTab?.Core?.GoBack(); break;
            case "adelante": ActiveTab?.Core?.GoForward(); break;
            case "recargar": ReloadOrStop(); break;
            case "oscuro": ShowDarkPopup(); break;
            default: RunAction(id switch
            {
                "inicio" => "inicio", "descargas" => "descargas", "captura" => "captura", "dividir" => "dividir",
                "panel" => "panelLateral", "pip" => "pip", "notas" => "notas", "paleta" => "paleta", _ => id,
            }); break;
        }
    }

    // ------------------------------------------------------------------ omnibox

    void BeginEdit(bool selectAll, string? text = null)
    {
        if (_rToolbar.IsEmpty) { RevealChrome(); if (_rToolbar.IsEmpty) return; }
        var t = ActiveTab;
        _editing = true;
        _suppressComplete = true;
        _url.Text = text ?? (t == null || t.IsNewTab ? "" : t.Url);
        _suppressComplete = false;
        _url.Visible = true;
        _url.Focus();
        if (selectAll) _url.SelectAll(); else _url.Select(_url.TextLength, 0);
        Cursor = Cursors.Default;
        InvalidateToolbar();
    }

    void EndEdit()
    {
        if (!_editing) return;
        _editing = false;
        HideSuggestions();
        _url.Visible = false;
        InvalidateToolbar();
    }

    void Url_KeyDown(object? sender, KeyEventArgs e)
    {
        if (SuggestionKey(e)) { e.Handled = e.SuppressKeyPress = true; return; }
        if (e.KeyCode is Keys.Back or Keys.Delete) _deleting = true; // al borrar no se vuelve a completar
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            var target = Resolve(_url.Text);
            if (target == null) return;
            EndEdit();
            if (e.Alt) NewTab(target, true);
            else Navigate(target);
            ActiveTab?.Controller?.MoveFocus(Microsoft.Web.WebView2.Core.CoreWebView2MoveFocusReason.Programmatic);
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            EndEdit();
            ActiveTab?.Controller?.MoveFocus(Microsoft.Web.WebView2.Core.CoreWebView2MoveFocusReason.Programmatic);
        }
    }

    void Url_TextChanged(object? sender, EventArgs e)
    {
        if (_suppressComplete) return;
        if (_deleting || _url.SelectionStart != _url.TextLength) { _deleting = false; UpdateSuggestions(); return; }
        var typed = _url.Text;
        var completion = IsPrivate ? null : Store.Complete(typed);
        if (completion != null && completion.Length > typed.Length && completion.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
        {
            _suppressComplete = true;
            _url.Text = typed + completion[typed.Length..];
            _suppressComplete = false;
            _url.Select(typed.Length, completion.Length - typed.Length);
        }
        UpdateSuggestions();
    }
    bool _deleting;

    static string SearchUrl(string s)
    {
        var q = Uri.EscapeDataString(s);
        return Store.Settings.Search switch
        {
            "google" => "https://www.google.com/search?q=" + q,
            "ddg" => "https://duckduckgo.com/?q=" + q,
            "bing" => "https://www.bing.com/search?q=" + q,
            _ => "https://search.brave.com/search?q=" + q,
        };
    }

    // ------------------------------------------------------------------ teclado

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (HandleShortcut(keyData) || HandleEngineKey(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
