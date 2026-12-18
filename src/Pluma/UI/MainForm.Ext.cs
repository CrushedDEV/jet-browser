using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Extensiones: botón de la barra, iconos fijados, panel, ventanas de las extensiones e instalación.</summary>
partial class MainForm
{
    List<Extensions.Info> _exts = [];
    readonly Dictionary<string, Image?> _extIcons = new(StringComparer.Ordinal);
    readonly List<(Rectangle rect, string id)> _extButtons = [];
    Rectangle _rExt, _rInstall;
    string? _storeId;          // id de la extensión si la pestaña activa es su ficha en la tienda
    string? _installState;     // texto del botón mientras descarga / instala
    Font? _fGlyph;
    ExtPopup? _extPopup;
    static bool _extRelinked;
    (string id, long at) _extPopupClosed = ("", 0);

    // Iconos de Windows (Segoe Fluent Icons en Windows 11, MDL2 en Windows 10).
    const string GlyphPuzzle = "\uEA86", GlyphPin = "\uE718", GlyphUnpin = "\uE77A", GlyphMore = "\uE712";

    Font GlyphFont => _fGlyph ??= new Font(
        FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets", Sf(15), GraphicsUnit.Pixel);

    static bool FontExists(string name)
    {
        using var f = new Font(name, 10);
        return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    CoreWebView2Profile? AnyProfile => _tabs.FirstOrDefault(t => t.Core != null)?.Core?.Profile;

    // ------------------------------------------------------------------ carga de la lista

    async Task LoadExtensionsAsync()
    {
        var profile = AnyProfile;
        if (profile == null) return;
        // Tras pasar los datos de "Pluma" a "Jet", el motor aún apunta a las carpetas viejas de las
        // extensiones: se vuelven a registrar desde su sitio nuevo (mismo id, se conservan sus datos).
        if (Program.Migrated && !_extRelinked && Directory.Exists(Paths.Extensions))
        {
            _extRelinked = true;
            foreach (var dir in Directory.GetDirectories(Paths.Extensions).Where(d => !Path.GetFileName(d).StartsWith('.')))
                try { await profile.AddBrowserExtensionAsync(dir); } catch (Exception ex) { Program.Trace("reenlazar extensión: " + ex.Message); }
        }
        try
        {
            var infos = new List<Extensions.Info>();
            foreach (var (id, name, enabled) in await ListExtensionsAsync(profile))
            {
                // Solo las instaladas desde Jet (las internas del motor no se muestran).
                if (!Directory.Exists(Extensions.FolderOf(id))) continue;
                var info = await Task.Run(() => Extensions.Read(id, name)) ?? new Extensions.Info { Id = id, Name = name, Title = name };
                info.Enabled = enabled;
                infos.Add(info);
                if (!_extIcons.ContainsKey(id)) _extIcons[id] = LoadIcon(info.IconFile);
            }
            _exts = infos.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) { Program.Trace("extensiones: " + ex.Message); }
        LayoutChrome();
        InvalidateToolbar();
    }

    /// <summary>
    /// Lista del motor, elemento a elemento: incluye extensiones internas suyas que no se dejan
    /// leer desde fuera (lanzan al acceder); esas se saltan.
    /// </summary>
    static async Task<List<(string id, string name, bool enabled)>> ListExtensionsAsync(CoreWebView2Profile profile)
    {
        var result = new List<(string, string, bool)>();
        var list = await profile.GetBrowserExtensionsAsync();
        for (int i = 0; i < list.Count; i++)
        {
            try { var e = list[i]; result.Add((e.Id, e.Name, e.IsEnabled)); }
            catch { }
        }
        return result;
    }

    /// <summary>El objeto del motor para una extensión concreta (o null).</summary>
    static async Task<CoreWebView2BrowserExtension?> FindExtensionAsync(CoreWebView2Profile profile, string id)
    {
        var list = await profile.GetBrowserExtensionsAsync();
        for (int i = 0; i < list.Count; i++)
        {
            try { var e = list[i]; if (e.Id == id) return e; }
            catch { }
        }
        return null;
    }

    static Image? LoadIcon(string? file)
    {
        if (file == null) return null;
        try
        {
            using var fs = File.OpenRead(file);
            using var img = Image.FromStream(fs);
            return new Bitmap(img); // copia: no deja el archivo abierto
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ barra

    /// <summary>Coloca el botón de extensiones y los iconos fijados a la izquierda de <paramref name="right"/>.</summary>
    int LayoutExtensionButtons(int right, int cy, int b)
    {
        _extButtons.Clear();
        _rExt = new Rectangle(right - b, cy, b, b);
        int x = _rExt.X;
        foreach (var e in _exts.Where(e => e.Enabled && !Store.Settings.ExtUnpinned.Contains(e.Id)).Reverse().Take(6))
        {
            x -= b + S(2);
            _extButtons.Insert(0, (new Rectangle(x, cy, b, b), e.Id));
        }
        return x;
    }

    void PaintExtensionButtons(Graphics g)
    {
        if (_hover.Kind == HitKind.Ext) FillRound(g, _rExt, Theme.Hover, _rExt.Height / 2f);
        TextRenderer.DrawText(g, GlyphPuzzle, GlyphFont, _rExt, Theme.Icon,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        for (int i = 0; i < _extButtons.Count; i++)
        {
            var (r, id) = _extButtons[i];
            if (_hover.Kind == HitKind.ExtIcon && _hover.Index == i) FillRound(g, r, Theme.Hover, r.Height / 2f);
            var ir = Inset(r, S(8));
            if (_extIcons.TryGetValue(id, out var img) && img != null)
            {
                var old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, ir);
                g.InterpolationMode = old;
            }
            else
            {
                var name = _exts.FirstOrDefault(e => e.Id == id)?.Name ?? "?";
                using var bb = new SolidBrush(Theme.Accent);
                g.FillEllipse(bb, ir);
                TextRenderer.DrawText(g, name[..1].ToUpperInvariant(), _fBadge, Rectangle.Round(ir), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>Botón azul "Añadir a Jet" dentro del omnibox en las fichas de la Chrome Web Store.</summary>
    int LayoutInstallPill(int right, Rectangle omni)
    {
        _storeId = Extensions.StoreIdFrom(ActiveTab?.Url);
        if (_storeId == null) { _rInstall = Rectangle.Empty; return right; }
        var text = InstallPillText();
        var size = TextRenderer.MeasureText(text, PillFont, Size.Empty, TextFormatFlags.NoPadding);
        int h = S(26), w = size.Width + S(24);
        _rInstall = new Rectangle(right - w, omni.Y + (omni.Height - h) / 2, w, h);
        return _rInstall.X;
    }

    Font? _fPill;
    Font PillFont => _fPill ??= new Font(_fUrl.FontFamily, Sf(12.5f), FontStyle.Bold, GraphicsUnit.Pixel);

    string InstallPillText() =>
        _installState ?? (_storeId != null && _exts.Any(e => e.Id == _storeId) ? "✓ Añadida a Jet" : "Añadir a Jet");

    void PaintInstallPill(Graphics g)
    {
        if (_storeId == null) return;
        bool installed = _installState == null && _exts.Any(e => e.Id == _storeId);
        var bg = installed ? Theme.Hover : Theme.Accent;
        if (_hover.Kind == HitKind.Install) bg = ControlPaint.Light(bg, 0.15f);
        FillRound(g, _rInstall, bg, _rInstall.Height / 2f);
        TextRenderer.DrawText(g, InstallPillText(), PillFont, _rInstall, installed ? Theme.Text : Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    // ------------------------------------------------------------------ instalación

    async void InstallFromStore(string? id = null)
    {
        id ??= _storeId;
        if (id == null || _env == null || _installState != null) return;
        if (_exts.Any(e => e.Id == id)) { ShowExtensionsPanel(); return; }
        var profile = AnyProfile;
        if (profile == null) return;

        SetInstallState("Descargando…");
        Extensions.Package? pkg = null;
        try
        {
            var version = _env.BrowserVersionString;
            pkg = await Task.Run(() => Extensions.DownloadAsync(id, version));
        }
        catch (Exception ex)
        {
            SetInstallState(null);
            MessageBox.Show(this, "No se pudo descargar la extensión:\n" + ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetInstallState(null);
        ConfirmInstall(pkg, profile);
    }

    void SetInstallState(string? s)
    {
        _installState = s;
        LayoutChrome();
        InvalidateToolbar();
    }

    void ConfirmInstall(Extensions.Package pkg, CoreWebView2Profile profile)
    {
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var fS = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel);
        int lines = Math.Max(1, pkg.Warnings.Count);
        var p = new PopupPanel(this, new Size(S(440), S(132) + S(24) * lines + S(52)));
        bool decided = false;
        p.FormClosed += (_, _) => { fT.Dispose(); fS.Dispose(); if (!decided) Extensions.Discard(pkg); };
        p.PaintContent = (g, pp) =>
        {
            int pad = S(20), w = pp.ClientSize.Width, y = S(18);
            TextRenderer.DrawText(g, $"¿Añadir «{pkg.Name}»?", fT, new Rectangle(pad, y, w - pad * 2, S(26)), Theme.Text,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += S(36);
            TextRenderer.DrawText(g, pkg.Warnings.Count > 0 ? "Podrá:" : "No necesita permisos especiales.", fS,
                new Rectangle(pad, y, w - pad * 2, S(20)), Theme.TextDim, TextFormatFlags.NoPrefix);
            y += S(26);
            foreach (var warn in pkg.Warnings)
            {
                using (var dot = new SolidBrush(Theme.TextDim)) g.FillEllipse(dot, pad + S(2), y + S(7), S(5), S(5));
                TextRenderer.DrawText(g, warn, fS, new Rectangle(pad + S(14), y, w - pad * 2 - S(14), S(22)), Theme.Text,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += S(24);
            }

            int by = pp.ClientSize.Height - S(20) - S(34);
            var add = new Rectangle(w - pad - S(140), by, S(140), S(34));
            var cancel = new Rectangle(add.X - S(8) - S(100), by, S(100), S(34));
            FillRound(g, add, pp.IsHover(add) ? ControlPaint.Light(Theme.Accent, 0.15f) : Theme.Accent, S(17));
            TextRenderer.DrawText(g, "Añadir extensión", PillFont, add, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (pp.IsHover(cancel)) FillRound(g, cancel, Theme.Hover, S(17));
            TextRenderer.DrawText(g, "Cancelar", PillFont, cancel, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            pp.Clickables.Add((add, async () => { decided = true; pp.Close(); await FinishInstall(pkg, profile); }));
            pp.Clickables.Add((cancel, () => pp.Close()));
        };
        ShowPopupAt(p, _rInstall.IsEmpty ? _rExt : _rInstall);
    }

    async Task FinishInstall(Extensions.Package pkg, CoreWebView2Profile profile)
    {
        SetInstallState("Instalando…");
        try
        {
            var path = await Task.Run(() => Extensions.Commit(pkg));
            await profile.AddBrowserExtensionAsync(path);
            Store.Settings.ExtUnpinned.Remove(pkg.Id);
            Store.SaveSettingsSoon();
            await LoadExtensionsAsync();
        }
        catch (Exception ex)
        {
            Extensions.Discard(pkg);
            MessageBox.Show(this, "No se pudo instalar la extensión:\n" + ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { SetInstallState(null); }
        // Las páginas ya abiertas no tienen sus scripts: se recargan las que no son internas.
        foreach (var t in _tabs) if (t.Core != null && !t.IsNewTab && t != ActiveTab) t.Core.Reload();
    }

    // ------------------------------------------------------------------ actualizaciones (cada 3 días, en segundo plano)

    async Task UpdateExtensionsAsync()
    {
        if (_env == null || (DateTime.UtcNow - Store.Settings.ExtUpdated).TotalDays < 3) return;
        await Task.Delay(TimeSpan.FromSeconds(45));
        var profile = AnyProfile;
        if (profile == null) return;
        var version = _env.BrowserVersionString;
        int updated = 0;
        foreach (var info in _exts.ToList())
        {
            if (!Directory.Exists(Extensions.FolderOf(info.Id))) continue;
            try
            {
                var url = await Task.Run(() => Extensions.CheckUpdateAsync(info.Id, info.Version, version));
                if (url == null) continue;
                var pkg = await Task.Run(() => Extensions.DownloadAsync(info.Id, version, url));
                await ReplaceExtensionFiles(profile, pkg);
                updated++;
            }
            catch (Exception ex) { Program.Trace($"actualizar {info.Id}: {ex.Message}"); }
        }
        Store.Settings.ExtUpdated = DateTime.UtcNow;
        Store.SaveSettingsSoon();
        if (updated > 0) await LoadExtensionsAsync();
    }

    /// <summary>Nueva versión en la misma carpeta y mismo id: sus datos (inicios de sesión, ajustes) se conservan.</summary>
    static async Task ReplaceExtensionFiles(CoreWebView2Profile profile, Extensions.Package pkg)
    {
        var ext = await FindExtensionAsync(profile, pkg.Id);
        bool wasEnabled = ext?.IsEnabled ?? true;
        if (ext != null && wasEnabled) await ext.EnableAsync(false);
        try
        {
            var path = await Task.Run(() => Extensions.Commit(pkg));
            await profile.AddBrowserExtensionAsync(path); // vuelve a leer la carpeta
        }
        finally
        {
            ext = await FindExtensionAsync(profile, pkg.Id);
            if (ext != null && wasEnabled && !ext.IsEnabled) await ext.EnableAsync(true);
        }
    }

    // ------------------------------------------------------------------ panel de extensiones

    void ShowExtensionsPanel()
    {
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var fS = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel);
        int rows = Math.Max(1, _exts.Count);
        var p = new PopupPanel(this, new Size(S(320), S(56) + S(44) * rows + S(58)));
        p.FormClosed += (_, _) => { fT.Dispose(); fS.Dispose(); };
        p.PaintContent = (g, pp) =>
        {
            int pad = S(18), w = pp.ClientSize.Width, y = S(14);
            TextRenderer.DrawText(g, "Extensiones", fT, new Rectangle(pad, y, w - pad * 2, S(28)), Theme.Text, TextFormatFlags.VerticalCenter);
            y = S(52);
            if (_exts.Count == 0)
            {
                TextRenderer.DrawText(g, "Aún no tienes extensiones.", fS, new Rectangle(pad, y, w - pad * 2, S(44)), Theme.TextDim, TextFormatFlags.VerticalCenter);
                y += S(44);
            }
            foreach (var e in _exts.ToList())
            {
                var row = new Rectangle(S(8), y, w - S(16), S(40));
                var pin = new Rectangle(row.Right - S(68), row.Y + S(4), S(32), S(32));
                var more = new Rectangle(row.Right - S(34), row.Y + S(4), S(32), S(32));
                bool overButtons = pp.IsHover(pin) || pp.IsHover(more);
                if (pp.IsHover(row) && !overButtons) FillRound(g, row, Theme.Hover, S(8));
                var ir = new Rectangle(row.X + S(10), row.Y + S(10), S(20), S(20));
                if (_extIcons.TryGetValue(e.Id, out var img) && img != null)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    if (e.Enabled) g.DrawImage(img, ir);
                    else ControlPaint.DrawImageDisabled(g, new Bitmap(img, ir.Size), ir.X, ir.Y, Theme.Popup);
                }
                TextRenderer.DrawText(g, e.Name, fS, new Rectangle(ir.Right + S(12), row.Y, pin.X - ir.Right - S(16), row.Height),
                    e.Enabled ? Theme.Text : Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                bool pinned = !Store.Settings.ExtUnpinned.Contains(e.Id);
                if (pp.IsHover(pin)) FillRound(g, pin, Theme.Pressed, S(16));
                if (e.Enabled)
                {
                    TextRenderer.DrawText(g, pinned ? GlyphUnpin : GlyphPin, GlyphFont, pin, pinned ? Theme.Accent : Theme.TextDim,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    pp.Clickables.Add((pin, () =>
                    {
                        if (pinned) Store.Settings.ExtUnpinned.Add(e.Id); else Store.Settings.ExtUnpinned.Remove(e.Id);
                        Store.SaveSettingsSoon();
                        LayoutChrome();
                        InvalidateToolbar();
                    }));
                }
                if (pp.IsHover(more)) FillRound(g, more, Theme.Pressed, S(16));
                TextRenderer.DrawText(g, GlyphMore, GlyphFont, more, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                var moreScreen = pp.RectangleToScreen(more);
                pp.Clickables.Add((more, () => ShowExtensionMenu(e.Id, new Point(moreScreen.Left, moreScreen.Bottom))));
                var anchor = _rExt;
                pp.Clickables.Add((row, () => { pp.Close(); OpenExtension(e.Id, anchor); }));
                y += S(44);
            }

            using (var sp = new Pen(Theme.PopupBorder)) g.DrawLine(sp, pad, y + S(6), w - pad, y + S(6));
            var store = new Rectangle(S(8), y + S(12), w - S(16), S(38));
            if (pp.IsHover(store)) FillRound(g, store, Theme.Hover, S(8));
            TextRenderer.DrawText(g, "Conseguir extensiones en la Chrome Web Store", fS, new Rectangle(pad, store.Y, w - pad * 2, store.Height), Theme.Accent,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            pp.Clickables.Add((store, () => { pp.Close(); NewTab("https://chromewebstore.google.com/category/extensions", true); }));
        };
        ShowPopupAt(p, _rExt);
    }

    void ShowExtensionMenu(string id, Point screen)
    {
        var e = _exts.FirstOrDefault(x => x.Id == id);
        if (e == null) return;
        var m = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            Font = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel),
            Padding = new Padding(S(4)),
        };
        ToolStripMenuItem Item(string text, Action a, bool enabled = true)
        {
            var it = new ToolStripMenuItem(text) { ForeColor = Theme.Text, Padding = new Padding(S(6), S(5), S(6), S(5)), Enabled = enabled };
            it.Click += (_, _) => a();
            return it;
        }
        var title = new ToolStripMenuItem(e.Name + (e.Version.Length > 0 ? "  " + e.Version : "")) { Enabled = false };
        m.Items.Add(title);
        m.Items.Add(new ToolStripSeparator());
        if (e.Options != null)
            m.Items.Add(Item("Opciones", () => NewTab($"chrome-extension://{e.Id}/{e.Options}", true), e.Enabled));
        bool pinned = !Store.Settings.ExtUnpinned.Contains(e.Id);
        m.Items.Add(Item(pinned ? "No fijar en la barra" : "Fijar en la barra", () =>
        {
            if (pinned) Store.Settings.ExtUnpinned.Add(e.Id); else Store.Settings.ExtUnpinned.Remove(e.Id);
            Store.SaveSettingsSoon();
            LayoutChrome();
            InvalidateToolbar();
        }, e.Enabled));
        m.Items.Add(Item(e.Enabled ? "Desactivar" : "Activar", () => SetExtensionEnabled(e.Id, !e.Enabled)));
        m.Items.Add(Item("Ver en la Chrome Web Store", () => NewTab($"https://chromewebstore.google.com/detail/{e.Id}", true)));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Quitar de Jet…", () => RemoveExtension(e.Id)));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    async void SetExtensionEnabled(string id, bool on)
    {
        var profile = AnyProfile;
        if (profile == null) return;
        try
        {
            var ext = await FindExtensionAsync(profile, id);
            if (ext != null) await ext.EnableAsync(on);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        await LoadExtensionsAsync();
    }

    async void RemoveExtension(string id, bool confirm = true)
    {
        var e = _exts.FirstOrDefault(x => x.Id == id);
        var profile = AnyProfile;
        if (e == null || profile == null) return;
        if (confirm && MessageBox.Show(this, $"¿Quitar «{e.Name}» de Jet?\nSe borrarán también sus datos.", "Quitar extensión",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            _extPopup?.Close();
            var ext = await FindExtensionAsync(profile, id);
            if (ext != null) await ext.RemoveAsync();
            await Task.Run(() => Extensions.TryDelete(Extensions.FolderOf(id)));
            Store.Settings.ExtUnpinned.Remove(id);
            Store.SaveSettingsSoon();
            _extIcons.Remove(id);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        await LoadExtensionsAsync();
    }

    // ------------------------------------------------------------------ ventana de la extensión

    /// <summary>Abre la ventana de la acción de la extensión (o sus opciones si no tiene).</summary>
    void OpenExtension(string id, Rectangle anchor)
    {
        var e = _exts.FirstOrDefault(x => x.Id == id);
        if (e == null || _env == null) return;
        if (!e.Enabled) { ShowExtensionMenu(id, RectangleToScreen(anchor).Location); return; }
        if (e.Popup == null)
        {
            if (e.Options != null) NewTab($"chrome-extension://{e.Id}/{e.Options}", true);
            return;
        }
        if (_extPopup is { IsDisposed: false } open)
        {
            bool same = open.ExtensionId == id;
            open.Close();
            if (same) return; // segundo clic en el mismo icono: se cierra
        }
        // El clic en el icono ya cerró la ventana al quitarle el foco: no se vuelve a abrir.
        if (_extPopupClosed.id == id && Environment.TickCount64 - _extPopupClosed.at < 400) return;
        var screen = RectangleToScreen(anchor);
        var popup = new ExtPopup(this, _env, id, $"chrome-extension://{e.Id}/{e.Popup}", new Point(screen.Right, screen.Bottom + S(4)));
        _extPopup = popup;
        var stop = WatchOutsideClicks(pt => popup.Bounds.Contains(pt), () => { if (!popup.IsDisposed) popup.Close(); });
        popup.FormClosed += (_, _) =>
        {
            stop();
            if (_extPopup == popup) _extPopup = null;
            _extPopupClosed = (id, Environment.TickCount64);
        };
        popup.Show(this);
    }

    /// <summary>Enlaces que abre la extensión: van a pestañas normales.</summary>
    internal void OpenFromExtension(string url) => NewTab(url, true);
}

/// <summary>Ventana flotante de una extensión (lo que en Chrome se abre al pulsar su icono).</summary>
sealed class ExtPopup : Form
{
    public string ExtensionId { get; }
    readonly MainForm _owner;
    readonly CoreWebView2Environment _env;
    readonly string _url;
    readonly Point _anchorTopRight;
    CoreWebView2Controller? _ctl;
    readonly System.Windows.Forms.Timer _fit = new() { Interval = 150 };
    int _fitTicks;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public ExtPopup(MainForm owner, CoreWebView2Environment env, string id, string url, Point anchorTopRight)
    {
        _owner = owner; _env = env; _url = url; _anchorTopRight = anchorTopRight;
        ExtensionId = id;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Popup;
        KeyPreview = true;
        // Empieza pequeña y crece hasta el tamaño que pide la página (como en Chrome).
        SetSize(new Size(owner.S(320), owner.S(120)));
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } // sombra
    }

    void SetSize(Size s)
    {
        var wa = Screen.FromPoint(_anchorTopRight).WorkingArea;
        int x = Math.Max(wa.Left + 8, Math.Min(_anchorTopRight.X - s.Width, wa.Right - s.Width - 8));
        Bounds = new Rectangle(x, _anchorTopRight.Y, s.Width, Math.Min(s.Height, wa.Bottom - _anchorTopRight.Y - 8));
        if (_ctl != null) _ctl.Bounds = ClientRectangle;
    }

    protected override async void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        int border = ColorTranslator.ToWin32(Theme.PopupBorder); DwmSetWindowAttribute(Handle, 34, ref border, 4);
        try
        {
            var co = _env.CreateCoreWebView2ControllerOptions();
            co.ScriptLocale = "es-ES";
            _ctl = await _env.CreateCoreWebView2ControllerAsync(Handle, co);
            if (IsDisposed) { _ctl.Close(); return; }
            _ctl.DefaultBackgroundColor = Theme.Popup;
            _ctl.Bounds = ClientRectangle;
            var core = _ctl.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.WindowCloseRequested += (_, _) => BeginInvoke(Close);
            core.NewWindowRequested += (_, a) =>
            {
                a.Handled = true;
                var u = a.Uri;
                BeginInvoke(() => { _owner.OpenFromExtension(u); Close(); });
            };
            core.NavigationCompleted += (_, _) => { _fitTicks = 0; _fit.Start(); };
            _fit.Tick += async (_, _) => await FitToContent(core);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(SizeProbeJs);
            core.Navigate(_url);
            _ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        catch (Exception ex)
        {
            Program.Trace("popup extensión: " + ex.Message);
            Close();
        }
    }

    /// <summary>
    /// Tamaño "preferido" de la página, como lo calcula Chrome para sus ventanas de extensión:
    /// el contenido a su ancho natural (max-content). Se toma una primera medida justo antes de que
    /// corra el primer script de la página (el CSS ya declara su tamaño y aún nadie lo ha cambiado).
    /// </summary>
    const string SizeProbeJs = """
        (function(){
          if (window.top !== window) return;
          function pref(){
            const d = document.documentElement, b = document.body, old = d.getAttribute('style');
            d.style.setProperty('width', 'max-content'); d.style.setProperty('height', 'max-content');
            const r = d.getBoundingClientRect(), br = b ? b.getBoundingClientRect() : r;
            const w = Math.ceil(Math.max(r.width, br.width)), h = Math.ceil(Math.max(r.height, br.height));
            if (old === null) d.removeAttribute('style'); else d.setAttribute('style', old);
            return [w, h];
          }
          window.__plPref = function(){ const e = window.__plEarly || [0,0], c = document.body ? pref() : [0,0]; return [Math.max(e[0], c[0]), Math.max(e[1], c[1])]; };
          const mo = new MutationObserver(function(){
            if (document.body && document.querySelector('script')) { try { window.__plEarly = pref(); } catch (e) {} mo.disconnect(); }
          });
          mo.observe(document, { childList: true, subtree: true });
        })();
        """;

    /// <summary>Como Chrome: la ventana toma el tamaño del contenido (entre 25×25 y 800×600).</summary>
    async Task FitToContent(CoreWebView2 core)
    {
        if (++_fitTicks > 20) { _fit.Stop(); return; }
        try
        {
            var r = await core.ExecuteScriptAsync("window.__plPref ? window.__plPref() : null");
            if (r == "null" || IsDisposed) return;
            var parts = r.Trim('[', ']').Split(',');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h)) return;
            double z = _owner.DeviceDpi / 96.0;
            var size = new Size((int)(Math.Clamp(w, 25, 800) * z), (int)(Math.Clamp(h, 25, 600) * z));
            if (size != ClientSize) SetSize(size);
        }
        catch { }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Program.Trace($"popup desactivado focus={ContainsFocus} active={Form.ActiveForm?.GetType().Name}");
        // Al pasar el foco a la propia página de la extensión la ventana sigue activa; al hacer clic fuera, se cierra.
        BeginInvoke(() => { if (!ContainsFocus && Form.ActiveForm != this) Close(); });
    }

    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Program.Trace("popup cerrado");
        _fit.Stop();
        _fit.Dispose();
        _ctl?.Close();
        _ctl = null;
        base.OnFormClosed(e);
    }
}
