using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Panel flotante pintado a mano (escudos, modo oscuro). Se cierra al perder el foco.</summary>
sealed class PopupPanel : Form
{
    public Action<Graphics, PopupPanel>? PaintContent;
    public readonly List<(Rectangle rect, Action click)> Clickables = [];
    Point _mouse = new(-1, -1);
    readonly MainForm _owner;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public PopupPanel(MainForm owner, Size size)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Popup;
        Size = size;
        KeyPreview = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    public int S(float v) => _owner.S(v);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        int border = ColorTranslator.ToWin32(Theme.PopupBorder); DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Clickables.Clear();
        PaintContent?.Invoke(g, this);
        foreach (var (r, _) in Clickables)
            if (r.Contains(_mouse)) { Cursor = Cursors.Hand; return; }
        Cursor = Cursors.Default;
    }

    public bool IsHover(Rectangle r) => r.Contains(_mouse);

    protected override void OnMouseMove(MouseEventArgs e) { _mouse = e.Location; Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _mouse = new(-1, -1); Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        foreach (var (r, a) in Clickables.ToArray())
            if (r.Contains(e.Location)) { a(); Invalidate(); return; }
    }

    // ---------- helpers de dibujo
    public static void Toggle(Graphics g, Rectangle r, bool on, bool enabled = true)
    {
        var track = on ? (enabled ? Theme.Accent : Color.FromArgb(80, 84, 130)) : Theme.ToggleOff;
        using (var gp = Icons.RoundRect(r, r.Height / 2f))
        using (var b = new SolidBrush(track)) g.FillPath(b, gp);
        int d = r.Height - 6;
        var knob = new Rectangle(on ? r.Right - d - 3 : r.X + 3, r.Y + 3, d, d);
        using var kb = new SolidBrush(enabled ? Color.White : Color.FromArgb(170, 170, 176));
        g.FillEllipse(kb, knob);
    }
}

partial class MainForm
{
    PopupPanel? _popup;

    void ShowPopupAt(PopupPanel p, Rectangle anchor)
    {
        _popup?.Close();
        _popup = p;
        if (anchor.IsEmpty) anchor = _rMenu.IsEmpty ? new Rectangle(ClientSize.Width - S(60), S(8), S(40), S(30)) : _rMenu; // botón oculto en la barra
        var screen = RectangleToScreen(anchor);
        var x = Math.Min(screen.Right - p.Width + S(8), Screen.FromHandle(Handle).WorkingArea.Right - p.Width - S(8));
        p.Location = new Point(Math.Max(S(8), x), screen.Bottom + S(6));
        var stop = WatchOutsideClicks(pt => p.Bounds.Contains(pt) || p.Controls.OfType<ComboBox>().Any(c => c.DroppedDown), () => { if (!p.IsDisposed) p.Close(); });
        p.FormClosed += (_, _) => { stop(); OverlayClosed(); if (_popup == p) _popup = null; };
        p.Show(this);
    }

    void ShowShieldsPopup()
    {
        var tab = ActiveTab;
        if (tab == null || tab.IsNewTab) return;
        var site = Adblock.SiteOf(tab.Host);
        if (site.Length == 0) return;
        var p = new PopupPanel(this, new Size(S(320), S(236)));
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var fN = new Font(_fUrl.FontFamily, Sf(40), FontStyle.Bold, GraphicsUnit.Pixel);
        var fS = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel);
        var fXs = new Font(_fUrl.FontFamily, Sf(11.5f), GraphicsUnit.Pixel);
        p.FormClosed += (_, _) => { fT.Dispose(); fN.Dispose(); fS.Dispose(); fXs.Dispose(); };
        p.PaintContent = (g, pp) =>
        {
            bool on = !Store.Settings.ShieldsOff.Contains(site);
            int pad = S(18), w = pp.ClientSize.Width;
            Icons.Shield(g, new RectangleF(pad, S(18), S(26), S(26)), on);
            TextRenderer.DrawText(g, site, fT, new Rectangle(pad + S(36), S(16), w - pad * 2 - S(36), S(30)), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var row = new Rectangle(S(10), S(58), w - S(20), S(40));
            if (pp.IsHover(row)) { using var hb = new SolidBrush(Theme.Hover); using var gp = Icons.RoundRect(row, S(8)); g.FillPath(hb, gp); }
            TextRenderer.DrawText(g, on ? "Escudos ACTIVADOS para este sitio" : "Escudos DESACTIVADOS para este sitio", fS,
                new Rectangle(pad, row.Y, w - pad * 2 - S(50), row.Height), on ? Theme.Text : Theme.TextDim, TextFormatFlags.VerticalCenter);
            PopupPanel.Toggle(g, new Rectangle(w - pad - S(40), row.Y + (row.Height - S(22)) / 2, S(40), S(22)), on);
            pp.Clickables.Add((row, () =>
            {
                if (on) Store.Settings.ShieldsOff.Add(site); else Store.Settings.ShieldsOff.Remove(site);
                Store.SaveSettingsSoon();
                foreach (var t in _tabs) if (Adblock.SiteOf(t.Host) == site) { t.SiteScriptHost = ""; t.Core?.Reload(); }
                InvalidateToolbar();
            }));

            using (var sp = new Pen(Theme.PopupBorder)) g.DrawLine(sp, pad, S(110), w - pad, S(110));
            var n = on ? tab.Blocked.ToString("N0") : "—";
            TextRenderer.DrawText(g, n, fN, new Rectangle(pad - S(2), S(118), w - pad * 2, S(54)), on ? Theme.Shield : Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "anuncios, rastreadores y popups bloqueados en esta página", fS,
                new Rectangle(pad, S(172), w - pad * 2, S(36)), Theme.TextDim, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, $"Total: {Store.Settings.TotalBlocked:N0} bloqueados con Jet", fXs,
                new Rectangle(pad, S(208), w - pad * 2, S(20)), Color.FromArgb(110, 113, 122), TextFormatFlags.NoPadding);
        };
        ShowPopupAt(p, _rShield);
    }

    void ShowDarkPopup()
    {
        var tab = ActiveTab;
        var site = tab == null || tab.IsNewTab ? "" : Adblock.SiteOf(tab.Host);
        var p = new PopupPanel(this, new Size(S(300), site.Length > 0 ? S(166) : S(112)));
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var fS = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel);
        p.FormClosed += (_, _) => { fT.Dispose(); fS.Dispose(); };
        p.PaintContent = (g, pp) =>
        {
            int pad = S(18), w = pp.ClientSize.Width;
            bool global = Store.Settings.Dark;
            bool siteOn = site.Length > 0 && !Store.Settings.DarkOff.Contains(site);
            Icons.Moon(g, new RectangleF(pad - S(2), S(14), S(26), S(26)), Color.FromArgb(255, 205, 96), true);
            TextRenderer.DrawText(g, "Modo oscuro", fT, new Rectangle(pad + S(32), S(12), w - pad * 2, S(30)), Theme.Text, TextFormatFlags.VerticalCenter);

            void Row(int y, string text, bool value, bool enabled, Action click)
            {
                var row = new Rectangle(S(10), y, w - S(20), S(40));
                if (enabled && pp.IsHover(row)) { using var hb = new SolidBrush(Theme.Hover); using var gp = Icons.RoundRect(row, S(8)); g.FillPath(hb, gp); }
                TextRenderer.DrawText(g, text, fS, new Rectangle(pad, y, w - pad * 2 - S(50), S(40)), enabled ? Theme.Text : Theme.TextDim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                PopupPanel.Toggle(g, new Rectangle(w - pad - S(40), y + S(9), S(40), S(22)), value, enabled);
                if (enabled) pp.Clickables.Add((row, click));
            }

            Row(S(56), "En todas las webs", global, true, () => SetDark(!global, null));
            if (site.Length > 0)
                Row(S(104), "En " + site, global && siteOn, global, () => SetDark(true, (site, !siteOn)));
        };
        ShowPopupAt(p, _rDark);
    }

    void SetDark(bool global, (string site, bool on)? siteChange)
    {
        Store.Settings.Dark = global;
        if (siteChange is { } sc)
        {
            if (sc.on) Store.Settings.DarkOff.Remove(sc.site); else Store.Settings.DarkOff.Add(sc.site);
        }
        Store.SaveSettingsSoon();
        var anyCore = _tabs.FirstOrDefault(t => t.Core != null)?.Core;
        if (anyCore != null) ApplyColorScheme(anyCore);
        foreach (var t in _tabs)
        {
            t.SiteScriptHost = ""; // la próxima navegación vuelve a registrar el script con el nuevo estado
            if (t.Core == null || t.IsNewTab) continue;
            bool on = global && !Store.Settings.DarkOff.Contains(Adblock.SiteOf(t.Host));
            try { t.Core.PostWebMessageAsJson(on ? "{\"t\":\"dark\",\"on\":true}" : "{\"t\":\"dark\",\"on\":false}"); } catch { }
            if (t.Core != null && t.Source() is { } src) RegisterSiteScript(t, src, t.Host);
        }
        InvalidateToolbar();
    }

    // ------------------------------------------------------------------ menú principal

    void ShowMainMenu()
    {
        var m = NewMenu();
        var t = ActiveTab;
        m.Items.Add(MenuItem("Nueva pestaña", () => NewTab(null, true), "Ctrl+T"));
        m.Items.Add(MenuItem("Nueva ventana privada", () => OpenPrivateWindow(), "Ctrl+Mayús+N"));
        m.Items.Add(MenuItem("Reabrir pestaña cerrada", ReopenClosed, "Ctrl+Mayús+T"));
        m.Items.Add(new ToolStripSeparator());
        if (!IsPrivate) m.Items.Add(MenuItem("Historial", () => OpenInternal("historial.html"), "Ctrl+H"));
        var bm = MenuItem("Marcadores", () => { });
        bm.DropDownItems.Add(MenuItem("Añadir esta página…", () => { if (!_rStar.IsEmpty) ShowBookmarkPopup(); }, "Ctrl+D", !_rStar.IsEmpty));
        bm.DropDownItems.Add(MenuItem((Store.Settings.BookmarksBar == "siempre" ? "✓  " : "     ") + "Mostrar la barra de marcadores", () => RunAction("barraMarcadores"), "Ctrl+Mayús+B"));
        bm.DropDownItems.Add(MenuItem("Administrar marcadores", () => OpenInternal("marcadores.html"), "Ctrl+Mayús+O"));
        bm.DropDownItems.Add(new ToolStripSeparator());
        if (bm.DropDown is ToolStripDropDownMenu bmd) { bmd.ShowImageMargin = true; bmd.ShowItemToolTips = true; }
        FillFolder(bm.DropDownItems, Store.BookmarkBar.Children!.Take(20));
        m.Items.Add(bm);
        m.Items.Add(MenuItem("Descargas", ShowDownloadsPopup, "Ctrl+J"));
        m.Items.Add(new ToolStripSeparator());

        var zoom = (int)Math.Round((t?.Controller?.ZoomFactor ?? 1) * 100);
        var z = MenuItem($"Zoom  ({zoom}%)", () => { });
        z.DropDownItems.Add(MenuItem("Acercar", () => { if (t?.Controller != null) t.Controller.ZoomFactor = Math.Min(5, t.Controller.ZoomFactor + 0.1); }, "Ctrl++"));
        z.DropDownItems.Add(MenuItem("Alejar", () => { if (t?.Controller != null) t.Controller.ZoomFactor = Math.Max(0.25, t.Controller.ZoomFactor - 0.1); }, "Ctrl+-"));
        z.DropDownItems.Add(MenuItem("Restablecer", () => { if (t?.Controller != null) t.Controller.ZoomFactor = 1; }, "Ctrl+0"));
        m.Items.Add(z);
        m.Items.Add(MenuItem("Buscar en la página", () => { t?.Controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); SendKeys.Send("^f"); }, "Ctrl+F"));
        m.Items.Add(MenuItem("Imprimir…", () => t?.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser), "Ctrl+P"));
        var tools = MenuItem("Herramientas", () => { });
        tools.DropDownItems.Add(MenuItem("Captura de pantalla", () => Screenshot(false), "Ctrl+Mayús+S"));
        tools.DropDownItems.Add(MenuItem("Captura de la página completa", () => Screenshot(true), "Ctrl+Alt+S"));
        tools.DropDownItems.Add(MenuItem("Modo lectura", () => RunAction("lector"), "F9", t?.Readerable == true || (t != null && _readerOn.Contains(t))));
        tools.DropDownItems.Add(MenuItem("Vídeo flotante", TogglePip, "Alt+P"));
        tools.DropDownItems.Add(MenuItem("Vista dividida", ToggleSplit, "Ctrl+Alt+D"));
        tools.DropDownItems.Add(MenuItem("Notas", () => TogglePanelByUrl(NotesPanel), "Ctrl+Alt+N"));
        tools.DropDownItems.Add(MenuItem("Paleta de comandos", ShowPalette, "Ctrl+K"));
        tools.DropDownItems.Add(MenuItem("Bloquear un elemento…", StartPicker, "Ctrl+Alt+B"));
        tools.DropDownItems.Add(new ToolStripSeparator());
        tools.DropDownItems.Add(MenuItem("Herramientas para desarrolladores", () => t?.Core?.OpenDevToolsWindow(), "F12"));
        m.Items.Add(tools);
        var spaces = MenuItem("Espacios", () => { });
        foreach (var sp in _spaces)
        {
            var id = sp.Id;
            spaces.DropDownItems.Add(MenuItem((sp.Id == _space ? "✓  " : "     ") + (sp.Icon.Length > 0 ? sp.Icon + "  " : "") + sp.Name, () => SwitchSpace(id)));
        }
        spaces.DropDownItems.Add(new ToolStripSeparator());
        spaces.DropDownItems.Add(MenuItem("Nuevo espacio…", () => EditSpace(null)));
        m.Items.Add(spaces);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Extensiones", ShowExtensionsPanel));
        m.Items.Add(MenuItem("Rendimiento", () => BeginInvoke(ShowPerfPanel)));
        m.Items.Add(MenuItem("Borrar datos de navegación…", ClearBrowsingData));
        m.Items.Add(MenuItem("Ajustes", () => OpenInternal("ajustes.html"), "Ctrl+,"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Acerca de Jet", ShowAbout));
        m.Items.Add(MenuItem("Salir", () => { foreach (var w in Windows.ToList()) w.Close(); }));
        ShowMenu(m, PointToScreen(new Point(_rMenu.Right - S(260), _rMenu.Bottom + S(4))));
    }

    async void UpdateFiltersNow()
    {
        try
        {
            await Task.Run(() => Adblock.UpdateAsync(Paths.Adblock));
            Store.Settings.FiltersUpdated = DateTime.UtcNow;
            Store.SaveSettingsSoon();
            MessageBox.Show(this, "Filtros actualizados.", "Jet", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudieron actualizar los filtros:\n" + ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    async void ClearBrowsingData()
    {
        var r = MessageBox.Show(this, "¿Borrar historial, cookies, caché y datos de sitios?\nNo se puede deshacer.", "Borrar datos de navegación",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
        if (r != DialogResult.OK) return;
        await ClearData(history: true, cookies: true, cache: true, downloads: true);
    }

    void ShowAbout()
    {
        var wv = _env?.BrowserVersionString ?? "?";
        MessageBox.Show(this,
            "Jet 1.2 — navegador ligero\n\n" +
            $"Motor web: WebView2 (Chromium) {wv}\n" +
            "Escudos: adblock-rust, el motor de bloqueo de Brave (MPL-2.0),\n" +
            "con las listas de uBlock Origin, EasyList, EasyPrivacy y Brave.\n" +
            "Modo oscuro: integrado.",
            "Acerca de Jet", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

static class TabExt
{
    public static string? Source(this Browser.Tab t)
    {
        try { return t.Core?.Source; } catch { return null; }
    }
}

sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = true; }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
        if (e.Item.Selected && e.Item.Enabled)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var gp = Icons.RoundRect(r, 6);
            using var b = new SolidBrush(Theme.IsDark ? Color.FromArgb(54, 56, 64) : Color.FromArgb(232, 234, 237));
            e.Graphics.FillPath(b, gp);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? (e.TextFormat.HasFlag(TextFormatFlags.Right) ? Theme.TextDim : Theme.Text) : Theme.IconDisabled;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.TextDim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Pen(Theme.Separator);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Popup;
        public override Color MenuBorder => Theme.PopupBorder;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Theme.IsDark ? Color.FromArgb(54, 56, 64) : Color.FromArgb(232, 234, 237);
        public override Color ImageMarginGradientBegin => Theme.Popup;
        public override Color ImageMarginGradientMiddle => Theme.Popup;
        public override Color ImageMarginGradientEnd => Theme.Popup;
        public override Color SeparatorDark => Theme.Separator;
        public override Color SeparatorLight => Theme.Separator;
    }
}
