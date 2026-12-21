using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Acciones con nombre: las usan los atajos (personalizables), los gestos, la paleta y los botones.</summary>
partial class MainForm
{
    public sealed record ActionDef(string Id, string Name, string Keys);

    public static readonly ActionDef[] Actions =
    [
        new("nuevaPestana", "Nueva pestaña", "Ctrl+T"),
        new("cerrarPestana", "Cerrar pestaña", "Ctrl+W|Ctrl+F4"),
        new("reabrir", "Reabrir pestaña cerrada", "Ctrl+Shift+T"),
        new("siguientePestana", "Pestaña siguiente", "Ctrl+Tab|Ctrl+PageDown"),
        new("anteriorPestana", "Pestaña anterior", "Ctrl+Shift+Tab|Ctrl+PageUp"),
        new("atras", "Atrás", "Alt+Left"),
        new("adelante", "Adelante", "Alt+Right"),
        new("recargar", "Recargar", "F5|Ctrl+R"),
        new("recargarForzado", "Recargar sin caché", "Shift+F5|Ctrl+F5"),
        new("inicio", "Página de inicio", "Alt+Home"),
        new("barraDirecciones", "Ir a la barra de direcciones", "Ctrl+L|Alt+D|F6"),
        new("duplicar", "Duplicar pestaña", "Alt+Shift+D"),
        new("fijar", "Fijar o desfijar la pestaña", ""),
        new("silenciar", "Silenciar o activar sonido de la pestaña", "Ctrl+M"),
        new("nuevoGrupo", "Pestaña a un grupo nuevo", "Ctrl+Alt+G"),
        new("dividir", "Vista dividida", "Ctrl+Alt+D"),
        new("siguienteEspacio", "Espacio siguiente", "Ctrl+Alt+Right"),
        new("anteriorEspacio", "Espacio anterior", "Ctrl+Alt+Left"),
        new("nuevaVentana", "Nueva ventana", "Ctrl+N"),
        new("ventanaPrivada", "Nueva ventana privada", "Ctrl+Shift+N"),
        new("historial", "Historial", "Ctrl+H"),
        new("marcadores", "Administrar marcadores", "Ctrl+Shift+O"),
        new("anadirMarcador", "Añadir a marcadores", "Ctrl+D"),
        new("barraMarcadores", "Mostrar u ocultar la barra de marcadores", "Ctrl+Shift+B"),
        new("descargas", "Descargas", "Ctrl+J"),
        new("paleta", "Paleta de comandos", "Ctrl+K"),
        new("captura", "Captura de pantalla", "Ctrl+Shift+S"),
        new("capturaCompleta", "Captura de la página completa", "Ctrl+Alt+S"),
        new("buscar", "Buscar en la página", ""),
        new("imprimir", "Imprimir", ""),
        new("lector", "Modo lectura", "F9"),
        new("pip", "Vídeo flotante", "Alt+P"),
        new("panelLateral", "Panel lateral", "Ctrl+Shift+E"),
        new("notas", "Notas", "Ctrl+Alt+N"),
        new("modoCompacto", "Modo compacto", "Ctrl+Alt+C"),
        new("pantallaCompleta", "Pantalla completa", "F11"),
        new("modoOscuro", "Modo oscuro en esta web", "Ctrl+Alt+O"),
        new("escudos", "Escudos de este sitio", "Alt+Shift+S"),
        new("bloquearElemento", "Bloquear un elemento de la página", "Ctrl+Alt+B"),
        new("ajustes", "Ajustes", "Ctrl+Oemcomma"),
        new("arriba", "Ir arriba del todo", ""),
        new("abajo", "Ir abajo del todo", ""),
        new("cerrarOtras", "Cerrar las demás pestañas", ""),
        new("rendimiento", "Panel de rendimiento", ""),
        new("extensiones", "Extensiones", ""),
        new("bienvenida", "Volver a configurar Jet (bienvenida)", ""),
    ];

    readonly Dictionary<Keys, string> _keymap = [];
    bool _capturingKeys;

    void BuildShortcutMap()
    {
        _keymap.Clear();
        foreach (var a in Actions)
        {
            var keys = Store.Settings.Shortcuts.TryGetValue(a.Id, out var custom) ? custom : a.Keys;
            foreach (var part in keys.Split('|', StringSplitOptions.RemoveEmptyEntries))
                if (ParseKeys(part) is { } k) _keymap[k] = a.Id;
        }
    }

    /// <summary>"Ctrl+Shift+T", "Alt+ArrowLeft", "Ctrl+," → Keys. Admite nombres de JavaScript y de .NET.</summary>
    public static Keys? ParseKeys(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        Keys mods = Keys.None, key = Keys.None;
        foreach (var raw in text.Split('+'))
        {
            var p = raw.Trim();
            if (p.Length == 0) { key = Keys.Oemplus; continue; } // "Ctrl++"
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Keys.Control; continue;
                case "shift" or "mayús" or "mayus": mods |= Keys.Shift; continue;
                case "alt": mods |= Keys.Alt; continue;
                case "arrowleft" or "left" or "izquierda": key = Keys.Left; continue;
                case "arrowright" or "right" or "derecha": key = Keys.Right; continue;
                case "arrowup" or "up": key = Keys.Up; continue;
                case "arrowdown" or "down": key = Keys.Down; continue;
                case "," or "comma": key = Keys.Oemcomma; continue;
                case "." or "period": key = Keys.OemPeriod; continue;
                case "-" or "minus": key = Keys.OemMinus; continue;
                case "=" or "plus": key = Keys.Oemplus; continue;
                case " " or "space" or "espacio": key = Keys.Space; continue;
                case "esc" or "escape": key = Keys.Escape; continue;
                case "pageup": key = Keys.PageUp; continue;
                case "pagedown": key = Keys.PageDown; continue;
                case "backspace": key = Keys.Back; continue;
                case "enter": key = Keys.Enter; continue;
                case "multiply": key = Keys.Multiply; continue;
                case "divide": key = Keys.Divide; continue;
            }
            if (p.Length == 4 && p.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && char.IsDigit(p[3])) { key = Keys.NumPad0 + (p[3] - '0'); continue; }
            if (p.Length == 1 && char.IsDigit(p[0])) { key = Keys.D0 + (p[0] - '0'); continue; }
            if (p.Length == 1 && char.IsLetter(p[0])) { key = (Keys)char.ToUpperInvariant(p[0]); continue; }
            if (Enum.TryParse<Keys>(p, true, out var k)) key = k;
        }
        return key == Keys.None ? null : key | mods;
    }

    bool HandleShortcut(Keys k)
    {
        if (ShortcutFor(k) is not { } run) return false;
        run();
        return true;
    }

    /// <summary>Teclas que atiende el motor cuando el foco está en la web; aquí, cuando está en la barra de Jet.</summary>
    bool HandleEngineKey(Keys k)
    {
        if (_capturingKeys || ActiveTab is not { Core: { } core, Controller: { } ctl }) return false;
        switch (k)
        {
            case Keys.Control | Keys.F or Keys.F3: FindInPage(); return true;
            case Keys.Control | Keys.P: core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); return true;
            case Keys.F12 or Keys.Control | Keys.Shift | Keys.I: core.OpenDevToolsWindow(); return true;
            case Keys.Control | Keys.Oemplus or Keys.Control | Keys.Add: ctl.ZoomFactor = Math.Min(5, ctl.ZoomFactor + 0.1); return true;
            case Keys.Control | Keys.OemMinus or Keys.Control | Keys.Subtract: ctl.ZoomFactor = Math.Max(0.25, ctl.ZoomFactor - 0.1); return true;
            case Keys.Control | Keys.D0 or Keys.Control | Keys.NumPad0: ctl.ZoomFactor = 1; return true;
        }
        return false;
    }

    /// <summary>Abre el buscador del motor (el de siempre: contador, siguiente y anterior).</summary>
    void FindInPage()
    {
        if (ActiveTab?.Controller is not { } ctl) return;
        EndEdit();
        ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        BeginInvoke(() => SendKeys.Send("^f"));
    }

    /// <summary>La acción de una combinación de teclas, o null si no es de Jet.</summary>
    Action? ShortcutFor(Keys k)
    {
        if (_capturingKeys) return null;
        var key = k & Keys.KeyCode;
        bool ctrl = (k & Keys.Control) != 0, alt = (k & Keys.Alt) != 0;
        if (ctrl && !alt && key is >= Keys.D1 and <= Keys.D9)
        {
            var vis = _tabs.Where(t => t.SpaceId == _space).ToList();
            int n = key == Keys.D9 ? vis.Count - 1 : key - Keys.D1;
            return () => { if (n >= 0 && n < vis.Count) ActivateTab(_tabs.IndexOf(vis[n])); }; // como en Chrome: Ctrl+7 con 3 pestañas no hace nada
        }
        if (key == Keys.Escape && _fullscreen && ActiveTab?.Core?.ContainsFullScreenElement != true) return () => SetFullscreen(false);
        return _keymap.TryGetValue(k, out var id) ? () => RunAction(id) : null;
    }

    public void RunAction(string id)
    {
        var t = ActiveTab;
        switch (id)
        {
            case "nuevaPestana": NewTab(null, true); break;
            case "cerrarPestana": CloseTab(_active); break;
            case "reabrir": ReopenClosed(); break;
            case "siguientePestana": CycleTab(1); break;
            case "anteriorPestana": CycleTab(-1); break;
            case "atras": t?.Core?.GoBack(); break;
            case "adelante": t?.Core?.GoForward(); break;
            case "recargar": t?.Core?.Reload(); break;
            case "recargarForzado": ReloadHard(); break;
            case "inicio": Navigate(Store.Settings.HomeUrl.Length > 0 ? Resolve(Store.Settings.HomeUrl) ?? NewTabUrl : NewTabUrl); break;
            case "barraDirecciones": BeginEdit(true); break;
            case "duplicar": if (t != null) NewTab(t.Core?.Source ?? t.Url, true, t); break;
            case "fijar": if (t != null) Pin(t, !t.Pinned); break;
            case "silenciar": if (t != null) ToggleMute(t); break;
            case "nuevoGrupo": if (t != null) AddToNewGroup(t); break;
            case "dividir": ToggleSplit(); break;
            case "siguienteEspacio": CycleSpace(1); break;
            case "anteriorEspacio": CycleSpace(-1); break;
            case "nuevaVentana": OpenNewWindow(); break;
            case "buscar": FindInPage(); break;
            case "imprimir": t?.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); break;
            case "ventanaPrivada": OpenPrivateWindow(); break;
            case "historial": OpenInternal("historial.html"); break;
            case "marcadores": OpenInternal("marcadores.html"); break;
            case "anadirMarcador": if (!_rStar.IsEmpty) ShowBookmarkPopup(); break;
            case "barraMarcadores": PatchSetting("bookmarksBar", Store.Settings.BookmarksBar == "siempre" ? "nueva" : "siempre"); break;
            case "descargas": ShowDownloadsPopup(); break;
            case "paleta": ShowPalette(); break;
            case "captura": Screenshot(false); break;
            case "capturaCompleta": Screenshot(true); break;
            case "lector": if (t != null && (t.Readerable || _readerOn.Contains(t))) ToggleReader(); else Toast("Esta página no tiene modo lectura"); break;
            case "pip": TogglePip(); break;
            case "panelLateral":
                if (_openPanel != null) HidePanel();
                else TogglePanelByUrl(Store.Settings.Panels.Count > 0 ? Store.Settings.Panels[0] : NotesPanel);
                break;
            case "notas": TogglePanelByUrl(NotesPanel); break;
            case "modoCompacto": PatchSetting("compact", !Store.Settings.Compact); break;
            case "pantallaCompleta": SetFullscreen(!_fullscreen); break;
            case "modoOscuro":
                if (t != null && !t.IsNewTab)
                {
                    var site = Adblock.SiteOf(t.Host);
                    bool on = Store.Settings.Dark && !Store.Settings.DarkOff.Contains(site);
                    SetDark(on ? Store.Settings.Dark : true, (site, !on));
                }
                break;
            case "escudos": ShowShieldsPopup(); break;
            case "bloquearElemento": StartPicker(); break;
            case "ajustes": OpenInternal("ajustes.html"); break;
            case "arriba": _ = t?.Core?.ExecuteScriptAsync("window.scrollTo({top:0,behavior:'smooth'})"); break;
            case "abajo": _ = t?.Core?.ExecuteScriptAsync("window.scrollTo({top:document.documentElement.scrollHeight,behavior:'smooth'})"); break;
            case "cerrarOtras": if (t != null) foreach (var x in _visible.Where(x => x != t && !x.Pinned).ToList()) CloseTab(_tabs.IndexOf(x)); break;
            case "rendimiento": ShowPerfPanel(); break;
            case "extensiones": ShowExtensionsPanel(); break;
            case "bienvenida": OpenInternal("bienvenida.html"); break;
        }
    }

    /// <summary>Gesto de ratón (botón derecho + trazo) recibido de la página.</summary>
    void OnGesture(string g)
    {
        if (!Store.Settings.Gestures) return;
        if (Store.Settings.GestureMap.TryGetValue(g, out var action)) RunAction(action);
    }

    // ------------------------------------------------------------------ paleta de comandos

    void ShowPalette()
    {
        var pal = new PaletteForm(this);
        pal.Show(this);
    }

    /// <summary>Resultados de la paleta para un texto: acciones, pestañas, marcadores, historial y ajustes.</summary>
    internal List<(string kind, string title, string sub, Action run)> PaletteResults(string q)
    {
        var res = new List<(string, string, string, Action)>();
        var nq = Fold(q.Trim());
        bool Match(string s) => nq.Length == 0 || Fold(s).Contains(nq);

        if (q.Trim().Length > 0 && Resolve(q) is { } target)
        {
            bool isUrl = !target.StartsWith(SearchUrl(""), StringComparison.Ordinal);
            res.Add((isUrl ? "Ir a" : "Buscar", q.Trim(), isUrl ? target : SearchName, () => Navigate(target)));
        }
        foreach (var a in Actions.Where(a => Match(a.Name)).Take(nq.Length == 0 ? 8 : 6))
        {
            var keys = (Store.Settings.Shortcuts.TryGetValue(a.Id, out var c) ? c : a.Keys).Split('|')[0];
            var id = a.Id;
            res.Add(("Acción", a.Name, keys.Replace("Oemcomma", "Comma"), () => RunAction(id)));
        }
        foreach (var t in _tabs.Where(t => Match(t.Title) || Match(t.Url)).Take(6))
        {
            var tab = t;
            res.Add(("Pestaña", t.Title, t.IsNewTab ? "" : t.Host, () => ActivateTab(_tabs.IndexOf(tab))));
        }
        if (nq.Length > 0)
        {
            foreach (var b in Store.AllLinks().Where(b => Match(b.Title) || Match(b.Url ?? "")).Take(5))
            {
                var u = b.Url!;
                res.Add(("Marcador", b.Title, u, () => Navigate(u)));
            }
            if (!IsPrivate)
                foreach (var h in Store.QueryHistory(q.Trim(), 0, 5))
                {
                    var u = h.Url;
                    res.Add(("Historial", h.Title.Length > 0 ? h.Title : h.Url, h.Url, () => Navigate(u)));
                }
            foreach (var (sec, name) in new[] { ("apariencia", "Apariencia y temas"), ("barra", "Barra de herramientas"), ("nueva", "Pestaña nueva"), ("pestanas", "Pestañas"),
                         ("rendimiento", "Rendimiento"), ("privacidad", "Privacidad y seguridad"), ("sitios", "Permisos de sitios"), ("anuncios", "Bloqueo de anuncios"), ("buscador", "Buscador"), ("lector", "Modo lectura"), ("acerca", "Acerca de Jet"),
                         ("atajos", "Atajos y gestos"), ("panel", "Panel lateral"), ("sincronizacion", "Sincronización"), ("mods", "Mods y estilos") }.Where(x => Match(x.Item2)))
            {
                var s = sec;
                res.Add(("Ajustes", name, "", () => OpenInternal("ajustes.html#" + s)));
            }
        }
        return res.Take(12).ToList();
    }

    static string Fold(string s)
    {
        var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }
}

/// <summary>Paleta de comandos (Ctrl+K): escribe y salta a cualquier acción, pestaña, marcador o web.</summary>
sealed class PaletteForm : Form
{
    readonly MainForm _owner;
    readonly TextBox _box;
    List<(string kind, string title, string sub, Action run)> _items = [];
    int _sel;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public PaletteForm(MainForm owner)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Popup;
        KeyPreview = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        int w = Math.Min(owner.S(620), owner.ClientSize.Width - owner.S(40));
        var origin = owner.PointToScreen(Point.Empty);
        Bounds = new Rectangle(origin.X + (owner.ClientSize.Width - w) / 2, origin.Y + owner.S(70), w, owner.S(60));
        _box = new TextBox
        {
            BorderStyle = BorderStyle.None, BackColor = Theme.Popup, ForeColor = Theme.Text,
            Font = new Font("Segoe UI", owner.S(16), GraphicsUnit.Pixel), PlaceholderText = "Escribe una acción, una pestaña, un marcador o una web…",
            Bounds = new Rectangle(owner.S(48), owner.S(18), w - owner.S(64), owner.S(26)),
        };
        _box.TextChanged += (_, _) => Refresh2();
        _box.KeyDown += Box_KeyDown;
        Controls.Add(_box);
        Refresh2();
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int border = ColorTranslator.ToWin32(Theme.PopupBorder); DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); _box.Focus(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }

    int RowH => _owner.S(44);

    void Refresh2()
    {
        _items = _owner.PaletteResults(_box.Text);
        _sel = 0;
        Height = _owner.S(60) + (_items.Count > 0 ? _items.Count * RowH + _owner.S(10) : 0);
        Invalidate();
    }

    void Box_KeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Down: _sel = Math.Min(_items.Count - 1, _sel + 1); Invalidate(); e.SuppressKeyPress = true; break;
            case Keys.Up: _sel = Math.Max(0, _sel - 1); Invalidate(); e.SuppressKeyPress = true; break;
            case Keys.Escape: Close(); e.SuppressKeyPress = true; break;
            case Keys.Enter:
                e.SuppressKeyPress = true;
                if (_sel >= 0 && _sel < _items.Count) { var run = _items[_sel].run; Close(); run(); }
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = (e.Y - _owner.S(60)) / RowH;
        if (e.Y >= _owner.S(60) && i < _items.Count && i != _sel) { _sel = i; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = (e.Y - _owner.S(60)) / RowH;
        if (e.Y >= _owner.S(60) && i >= 0 && i < _items.Count) { var run = _items[i].run; Close(); run(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Popup);
        using var gf = new Font("Segoe MDL2 Assets", _owner.S(16), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, "\uE721", gf, new Rectangle(_owner.S(14), _owner.S(16), _owner.S(26), _owner.S(28)), Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (_items.Count == 0) return;
        using (var sp = new Pen(Theme.PopupBorder)) g.DrawLine(sp, 0, _owner.S(58), Width, _owner.S(58));
        using var fT = new Font("Segoe UI", _owner.S(14), GraphicsUnit.Pixel);
        using var fS = new Font("Segoe UI", _owner.S(12), GraphicsUnit.Pixel);
        int y = _owner.S(62);
        for (int i = 0; i < _items.Count; i++)
        {
            var (kind, title, sub, _) = _items[i];
            var row = new Rectangle(_owner.S(6), y, Width - _owner.S(12), RowH - _owner.S(2));
            if (i == _sel)
            {
                using var gp = Icons.RoundRect(row, _owner.S(8));
                using var b = new SolidBrush(Theme.Hover);
                g.FillPath(b, gp);
            }
            TextRenderer.DrawText(g, kind, fS, new Rectangle(_owner.S(16), y, _owner.S(80), RowH), Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            int subW = sub.Length > 0 ? Math.Min(_owner.S(220), TextRenderer.MeasureText(sub, fS).Width + _owner.S(4)) : 0;
            TextRenderer.DrawText(g, title, fT, new Rectangle(_owner.S(100), y, Width - _owner.S(120) - subW, RowH), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            if (subW > 0) TextRenderer.DrawText(g, sub, fS, new Rectangle(Width - _owner.S(16) - subW, y, subW, RowH), Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            y += RowH;
        }
    }
}
