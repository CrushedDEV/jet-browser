using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Herramientas: marcadores, descargas, capturas, lectura, vídeo flotante, vista flotante,
/// panel lateral y notas, ventana privada, información del sitio y bloqueo de elementos.</summary>
partial class MainForm
{
    // ================================================================== marcadores

    readonly List<(BookmarkNode node, Rectangle r)> _barItems = [];
    Rectangle _rBarMore;
    int _barOverflowFrom = -1;
    static readonly Dictionary<string, Bitmap> _favCache = new(StringComparer.OrdinalIgnoreCase);

    bool BookmarkBarVisible => Store.Settings.BookmarksBar switch
    {
        "siempre" => true,
        "nueva" => ActiveTab?.IsNewTab == true && Store.BookmarkBar.Children!.Count > 0,
        _ => false,
    };

    void LayoutBookmarkBar()
    {
        _barItems.Clear();
        _rBarMore = Rectangle.Empty;
        _barOverflowFrom = -1;
        if (_rBar.IsEmpty) return;
        int x = S(8), h = S(BarH - 6), y = _rBar.Y + (_rBar.Height - h) / 2;
        int limit = _rBar.Right - S(40);
        var items = Store.BookmarkBar.Children!;
        for (int i = 0; i < items.Count; i++)
        {
            var n = items[i];
            int tw = n.Title.Length == 0 ? 0 : Math.Min(S(150), TextRenderer.MeasureText(n.Title, _fSmall).Width);
            int w = S(30) + tw + (tw > 0 ? S(6) : 0);
            if (x + w > limit) { _barOverflowFrom = i; _rBarMore = new Rectangle(_rBar.Right - S(36), y, S(28), h); break; }
            _barItems.Add((n, new Rectangle(x, y, w, h)));
            x += w + S(2);
        }
    }

    void PaintBookmarkBar(Graphics g)
    {
        if (_barItems.Count == 0 && _barOverflowFrom < 0)
        {
            TextRenderer.DrawText(g, "Para tener aquí tus webs, pulsa ☆ en la barra de direcciones (o importa tus marcadores en Ajustes).", _fSmall,
                new Rectangle(S(14), _rBar.Y, _rBar.Width - S(28), _rBar.Height), Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            return;
        }
        for (int i = 0; i < _barItems.Count; i++)
        {
            var (n, r) = _barItems[i];
            if (_hover.Kind == HitKind.Bookmark && _hover.Index == i) FillRound(g, r, Theme.Hover, S(6));
            var ir = new Rectangle(r.X + S(7), r.Y + (r.Height - S(16)) / 2, S(16), S(16));
            if (n.Type == "folder") TextRenderer.DrawText(g, G.Folder, _fGlyphS, ir, Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            else if (Favicon(n.Url) is { } fav) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(fav, ir); }
            else Icons.Globe(g, ir, Theme.TextDim);
            if (n.Title.Length > 0)
                TextRenderer.DrawText(g, n.Title, _fSmall, new Rectangle(ir.Right + S(6), r.Y, r.Right - ir.Right - S(10), r.Height), Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        if (!_rBarMore.IsEmpty)
        {
            if (_hover.Kind == HitKind.BookmarkMore) FillRound(g, _rBarMore, Theme.Hover, S(6));
            TextRenderer.DrawText(g, "»", _fUrl, _rBarMore, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    static readonly HashSet<string> _favChecked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Icono ya guardado de un sitio (memoria o disco), sin pedir nada a la red: para pestañas dormidas.</summary>
    Bitmap? SavedIcon(string host)
    {
        if (host.Length == 0) return null;
        if (_favCache.TryGetValue(host, out var b)) return b;
        if (!_favChecked.Add(host)) return null;
        var file = Path.Combine(FavDir, host + ".png");
        if (!File.Exists(file)) return null;
        try { using var s = File.OpenRead(file); using var img = Image.FromStream(s); return _favCache[host] = new Bitmap(img, S(16), S(16)); } catch { return null; }
    }

    /// <summary>Al borrar el historial se borran también los iconos guardados de webs que no son marcadores (delatan qué has visitado).</summary>
    static void ForgetIcons()
    {
        try
        {
            if (!Directory.Exists(FavDir)) return;
            var keep = Store.AllLinks().Select(l => Uri.TryCreate(l.Url, UriKind.Absolute, out var u) ? u.Host : "").ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(FavDir, "*.png"))
                if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch { }
        }
        catch { }
    }

    // Iconos de los marcadores: en memoria → en disco (favicons\<host>.png) → se descargan una vez de la propia web.
    static readonly string FavDir = Path.Combine(Paths.Root, "favicons");
    static readonly HashSet<string> _favTried = new(StringComparer.OrdinalIgnoreCase);
    static readonly SemaphoreSlim _favGate = new(4, 4);
    static HttpClient? _favHttp;

    Bitmap? Favicon(string? url)
    {
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return null;
        if (_favCache.TryGetValue(u.Host, out var b)) return b;
        if (!_favTried.Add(u.Host)) return null;
        var file = Path.Combine(FavDir, u.Host + ".png");
        if (File.Exists(file))
        {
            try { using var s = File.OpenRead(file); using var img = Image.FromStream(s); return _favCache[u.Host] = new Bitmap(img, S(16), S(16)); } catch { }
        }
        if (!IsPrivate) _ = FetchFavicon(u);
        return null;
    }

    /// <summary>Iconos de los marcadores de la barra (y sus carpetas) que aún no estén guardados: una vez, en segundo plano.</summary>
    async Task PrefetchBookmarkIcons()
    {
        await Task.Delay(15000); // después del arranque, sin competir con la primera página
        foreach (var l in Store.AllLinks(Store.BookmarkBar).Take(200).ToList())
            if (!IsDisposed) Favicon(l.Url); // los que faltan se piden (máx. 4 a la vez)
    }

    /// <summary>Versión del motor instalado: nada de anunciarse como un Chrome antiguo (algunas webs lo rechazan).</summary>
    static string ChromeMajor => _envTask is { IsCompletedSuccessfully: true } t ? t.Result.BrowserVersionString.Split('.')[0] : "143";

    static async Task<byte[]?> Get(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/" + ChromeMajor + ".0.0.0 Safari/537.36");
            using var res = await _favHttp!.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (!res.IsSuccessStatusCode || (res.Content.Headers.ContentLength ?? 0) > 2_000_000) return null;
            var b = await res.Content.ReadAsByteArrayAsync();
            return b.Length is < 16 or > 2_000_000 ? null : b;
        }
        catch { return null; }
    }

    static Bitmap? Decode(byte[]? bytes)
    {
        if (bytes == null) return null;
        try { using var ms = new MemoryStream(bytes); using var ico = new Icon(ms, 32, 32); return ico.ToBitmap(); } catch { }
        try { using var ms = new MemoryStream(bytes); using var img = Image.FromStream(ms); return new Bitmap(img, 32, 32); } catch { return null; } // PNG, JPG, GIF… (SVG no)
    }

    /// <summary>El mejor icono que anuncia la página: rel="icon"/"shortcut icon"/"apple-touch-icon", que no sea SVG.</summary>
    static string? FindIconHref(string html)
    {
        string? best = null; int bestScore = -1;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, @"<link\b[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var tag = m.Value;
            var rel = System.Text.RegularExpressions.Regex.Match(tag, @"rel\s*=\s*[""']?([^""'>]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
            if (!rel.Contains("icon") || rel.Contains("mask")) continue;
            var href = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(tag, @"href\s*=\s*[""']?([^""'\s>]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value);
            if (href.Length == 0 || href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || tag.Contains("image/svg", StringComparison.OrdinalIgnoreCase)) continue;
            int score = rel.Contains("apple-touch") ? 1 : 2; // preferir el icono normal (más pequeño y nítido a 16 px)
            if (score > bestScore) { best = href; bestScore = score; }
        }
        return best;
    }

    void InvalidateBar() { if (!_rBar.IsEmpty) Invalidate(_rBar); }

    async Task FetchFavicon(Uri u)
    {
        await _favGate.WaitAsync();
        try
        {
            _favHttp ??= new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
            // 1) /favicon.ico  2) si no hay, el <link rel="icon"> de la página principal
            var bmp = Decode(await Get($"{u.Scheme}://{u.Host}/favicon.ico"));
            if (bmp == null)
            {
                var html = await Get($"{u.Scheme}://{u.Host}/");
                if (html != null && FindIconHref(System.Text.Encoding.UTF8.GetString(html, 0, Math.Min(html.Length, 200_000))) is { } href
                    && Uri.TryCreate(new Uri($"{u.Scheme}://{u.Host}/"), href, out var iconUri) && iconUri.Scheme is "https" or "http")
                    bmp = Decode(await Get(iconUri.AbsoluteUri));
            }
            if (bmp == null) return;
            using (bmp)
            {
                Directory.CreateDirectory(FavDir);
                bmp.Save(Path.Combine(FavDir, u.Host + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                var small = new Bitmap(bmp, S(16), S(16));
                if (IsHandleCreated) BeginInvoke(() => { _favCache[u.Host] = small; foreach (var w in Windows) w.InvalidateBar(); });
            }
        }
        catch { }
        finally { _favGate.Release(); }
    }

    void OpenBookmarkItem(int i, bool newTab)
    {
        if (i < 0 || i >= _barItems.Count) return;
        var (n, r) = _barItems[i];
        if (n.Type == "folder") { ShowFolderMenu(n, PointToScreen(new Point(r.Left, r.Bottom))); return; }
        if (n.Url == null) return;
        if (newTab) NewTab(n.Url, (ModifierKeys & Keys.Shift) != 0); else Navigate(n.Url);
    }

    void ShowFolderMenu(BookmarkNode folder, Point at)
    {
        var m = NewMenu();
        m.ShowImageMargin = true;
        m.ShowItemToolTips = true;
        FillFolder(m.Items, folder.Children ?? []);
        if (m.Items.Count == 0) m.Items.Add(MenuItem("(vacía)", () => { }, enabled: false));
        ShowMenu(m, at);
    }

    // Menús de marcadores como en Chrome: icono de la web, título recortado y el completo al pasar el ratón.
    const int BookmarkMenuChars = 46;
    static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd(' ', '|', '-', '·', ':') + "…";
    Bitmap? _folderIcon, _globeIcon;
    Bitmap MenuGlyph(ref Bitmap? cache, Action<Graphics, RectangleF> draw)
    {
        if (cache != null && cache.Width == S(16)) return cache;
        cache = new Bitmap(S(16), S(16));
        using var g = Graphics.FromImage(cache);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        draw(g, new RectangleF(0, 0, S(16), S(16)));
        return cache;
    }
    Bitmap FolderIcon => MenuGlyph(ref _folderIcon, (g, r) =>
    {
        using var f = new Font(GlyphFont.FontFamily, Sf(13), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, G.Folder, f, Rectangle.Round(r), Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    });
    Bitmap GlobeIcon => MenuGlyph(ref _globeIcon, (g, r) => Icons.Globe(g, RectangleF.Inflate(r, -Sf(1), -Sf(1)), Theme.TextDim));

    void FillFolder(ToolStripItemCollection items, IEnumerable<BookmarkNode> nodes)
    {
        foreach (var n in nodes)
        {
            if (n.Type == "folder")
            {
                var sub = MenuItem(Shorten(n.Title.Length > 0 ? n.Title : "Carpeta", BookmarkMenuChars), () => { });
                sub.Image = FolderIcon;
                sub.ImageScaling = ToolStripItemImageScaling.None;
                if (sub.DropDown is ToolStripDropDownMenu dd) { dd.ShowImageMargin = true; dd.ShowItemToolTips = true; }
                FillFolder(sub.DropDownItems, n.Children ?? []);
                if (sub.DropDownItems.Count == 0) sub.DropDownItems.Add(MenuItem("(vacía)", () => { }, enabled: false));
                foreach (ToolStripItem it in sub.DropDownItems) it.ForeColor = Theme.Text;
                items.Add(sub);
            }
            else
            {
                var url = n.Url;
                Uri.TryCreate(url, UriKind.Absolute, out var u);
                var host = u?.Host.StartsWith("www.") == true ? u.Host[4..] : u?.Host ?? url ?? "";
                var it = MenuItem(Shorten(n.Title.Length > 0 ? n.Title : host, BookmarkMenuChars), () => { if (url != null) Navigate(url); });
                it.Image = Favicon(url) ?? GlobeIcon;
                it.ImageScaling = ToolStripItemImageScaling.None;
                it.ToolTipText = (n.Title.Length > 0 ? n.Title + "\n" : "") + url;
                items.Add(it);
            }
        }
    }

    void ShowBookmarkOverflow()
    {
        if (_barOverflowFrom < 0) return;
        var m = NewMenu();
        m.ShowImageMargin = true;
        m.ShowItemToolTips = true;
        FillFolder(m.Items, Store.BookmarkBar.Children!.Skip(_barOverflowFrom));
        ShowMenu(m, PointToScreen(new Point(_rBarMore.Right, _rBarMore.Bottom)));
    }

    void ShowBookmarkItemMenu(int i, Point at)
    {
        if (i < 0 || i >= _barItems.Count) return;
        var n = _barItems[i].node;
        var m = NewMenu();
        if (n.Type == "link" && n.Url is { } url)
        {
            m.Items.Add(MenuItem("Abrir", () => Navigate(url)));
            m.Items.Add(MenuItem("Abrir en una pestaña nueva", () => NewTab(url, true)));
            m.Items.Add(MenuItem("Abrir en una ventana privada", () => OpenPrivateWindow(url)));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(MenuItem("Editar…", () => EditBookmark(n, _barItems[i].r)));
        }
        else m.Items.Add(MenuItem("Cambiar nombre…", () => ShowInputPopup("Nombre de la carpeta", n.Title, _barItems[i].r, s => { n.Title = s.Trim(); Store.SaveBookmarks(); LayoutChrome(); Invalidate(); BroadcastToInternal("bookmarks", "null"); })));
        m.Items.Add(MenuItem("Eliminar", () => { RemoveBookmark(n); }));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Administrar marcadores", () => OpenInternal("marcadores.html"), "Ctrl+Mayús+O"));
        ShowMenu(m, at);
    }

    static bool RemoveFrom(BookmarkNode parent, BookmarkNode n)
    {
        if (parent.Children == null) return false;
        if (parent.Children.Remove(n)) return true;
        return parent.Children.Any(c => c.Type == "folder" && RemoveFrom(c, n));
    }

    void RemoveBookmark(BookmarkNode n)
    {
        RemoveFrom(Store.Bookmarks, n);
        Store.SaveBookmarks();
        BookmarksChanged();
    }

    void BookmarksChanged()
    {
        foreach (var w in Windows) { w.LayoutChrome(); w.Invalidate(); }
        BroadcastToInternal("bookmarks", "null");
    }

    /// <summary>Estrella del omnibox: guarda al momento (en la barra) y deja editar nombre y carpeta.</summary>
    void ShowBookmarkPopup()
    {
        var t = ActiveTab;
        if (t == null || t.IsNewTab) return;
        var n = Store.FindBookmark(t.Url);
        bool isNew = n == null;
        if (n == null)
        {
            n = new BookmarkNode { Id = Guid.NewGuid().ToString("N")[..12], Type = "link", Title = t.Title, Url = t.Core?.Source ?? t.Url };
            Store.BookmarkBar.Children!.Add(n);
            Store.SaveBookmarks();
            BookmarksChanged();
        }
        EditBookmark(n, _rStar, isNew);
    }

    void EditBookmark(BookmarkNode n, Rectangle anchor, bool justAdded = false)
    {
        var folders = new List<BookmarkNode>();
        void Collect(BookmarkNode f) { foreach (var c in f.Children ?? []) if (c.Type == "folder") { folders.Add(c); Collect(c); } }
        Collect(Store.Bookmarks);
        var current = folders.FirstOrDefault(f => f.Children?.Contains(n) == true) ?? Store.BookmarkBar;

        var p = new PopupPanel(this, new Size(S(340), S(214)));
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var name = new TextBox { Text = n.Title, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Font = _fUrl, Bounds = new Rectangle(S(18), S(56), S(304), S(28)) };
        var folder = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Font = _fTab, Bounds = new Rectangle(S(18), S(110), S(304), S(28)) };
        foreach (var f in folders) folder.Items.Add(f.Title);
        folder.SelectedIndex = Math.Max(0, folders.IndexOf(current));
        p.Controls.Add(name); p.Controls.Add(folder);
        void Save()
        {
            n.Title = name.Text.Trim().Length > 0 ? name.Text.Trim() : n.Title;
            var target = folders.ElementAtOrDefault(folder.SelectedIndex) ?? current;
            if (target != current) { current.Children?.Remove(n); (target.Children ??= []).Add(n); }
            Store.SaveBookmarks();
            BookmarksChanged();
        }
        bool removed = false;
        p.FormClosed += (_, _) => { fT.Dispose(); if (!removed) Save(); };
        p.PaintContent = (g, pp) =>
        {
            int pad = S(18), w = pp.ClientSize.Width;
            TextRenderer.DrawText(g, justAdded ? "Marcador añadido" : "Editar marcador", fT, new Rectangle(pad, S(14), w, S(28)), Theme.Text, TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "Carpeta", _fSmall, new Rectangle(pad, S(90), w, S(18)), Theme.TextDim, TextFormatFlags.NoPadding);
            var ok = new Rectangle(w - pad - S(96), pp.ClientSize.Height - S(50), S(96), S(34));
            var del = new Rectangle(ok.X - S(8) - S(96), ok.Y, S(96), S(34));
            FillRound(g, ok, pp.IsHover(ok) ? ControlPaint.Light(Theme.Accent, 0.15f) : Theme.Accent, S(17));
            TextRenderer.DrawText(g, "Listo", PillFont, ok, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (pp.IsHover(del)) FillRound(g, del, Theme.Hover, S(17));
            TextRenderer.DrawText(g, "Eliminar", PillFont, del, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            pp.Clickables.Add((ok, () => pp.Close()));
            pp.Clickables.Add((del, () => { removed = true; RemoveBookmark(n); pp.Close(); }));
        };
        name.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; p.Close(); } };
        ShowPopupAt(p, anchor);
        name.Focus(); name.SelectAll();
    }

    // ================================================================== descargas

    sealed class Download
    {
        public CoreWebView2DownloadOperation? Op; // null = de otra sesión
        public CoreWebView2Controller? View;      // la vista que la empezó
        public string Name = "", Path = "";
        public long Received, Total;
        public string State = "en curso"; // en curso | ok | error | cancelado
    }
    readonly List<Download> _downloads = [];
    readonly List<CoreWebView2Controller> _downloadViews = []; // vistas ya cerradas que siguen vivas hasta acabar su descarga

    /// <summary>Cierra una vista. Si tiene una descarga a medias, la esconde y la cierra al terminar: cerrar la pestaña no corta la descarga.</summary>
    internal void CloseView(CoreWebView2Controller? view)
    {
        if (view == null) return;
        if (IsDisposed || !_downloads.Any(d => d.View == view && d.State == "en curso")) { view.Close(); return; }
        view.IsVisible = false;
        view.ParentWindow = Handle;
        view.CoreWebView2.IsMuted = true;
        view.CoreWebView2.Navigate("about:blank"); // la página en sí ya no hace falta
        _downloadViews.Add(view);
    }
    DateTime _dlPaint;

    void OnDownloadStarting(Tab tab, CoreWebView2DownloadStartingEventArgs e)
    {
        // Enlace de descarga que se abre en pestaña nueva: la pestaña se quedaría en blanco, sobra.
        bool blank = !tab.Floating && !tab.Committed && tab.OpenerId != 0;
        e.Handled = true; // sin la ventana de descargas de Edge: Jet muestra la suya
        var op = e.DownloadOperation;
        var d = new Download { Op = op, Path = e.ResultFilePath, View = tab.Controller, Name = System.IO.Path.GetFileName(e.ResultFilePath), Total = (long)(op.TotalBytesToReceive ?? 0) };
        _downloads.Insert(0, d);
        op.BytesReceivedChanged += (_, _) =>
        {
            d.Received = op.BytesReceived;
            d.Total = (long)(op.TotalBytesToReceive ?? (ulong)d.Total);
            if ((DateTime.UtcNow - _dlPaint).TotalMilliseconds > 250) { _dlPaint = DateTime.UtcNow; InvalidateToolbar(); _popup?.Invalidate(); }
        };
        op.StateChanged += (_, _) =>
        {
            d.State = op.State switch
            {
                CoreWebView2DownloadState.Completed => "ok",
                CoreWebView2DownloadState.Interrupted => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "cancelado" : "error",
                _ => "en curso",
            };
            d.Path = op.ResultFilePath;
            d.Received = Math.Max(d.Received, op.BytesReceived); // las pequeñas acaban sin avisar del progreso
            if (d.State != "en curso" && !IsPrivate)
            {
                Store.Downloads.Insert(0, new DownloadItem { Url = op.Uri, Path = d.Path, Total = d.Received, State = d.State, When = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
                Store.SaveDownloads();
            }
            if (d.State == "ok") Toast($"Descargado: {d.Name}", "Mostrar", () => ShowInFolder(d.Path));
            InvalidateToolbar(); _popup?.Invalidate();
            if (d.State != "en curso" && d.View is { } view && _downloadViews.Contains(view) && !_downloads.Any(x => x.View == view && x.State == "en curso"))
            {
                _downloadViews.Remove(view);
                BeginInvoke(view.Close);
            }
        };
        if (blank) BeginInvoke(() => CloseBlankTab(tab));
        LayoutChrome(); InvalidateToolbar();
        ShowDownloadsPopup();
    }

    void CloseBlankTab(Tab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0 || tab.Committed) return;
        var opener = _tabs.FirstOrDefault(t => t.Id == tab.OpenerId);
        bool was = tab == ActiveTab;
        tab.Url = ""; // no cuenta como "cerrada recientemente"
        CloseTab(i);
        if (was && opener != null) ActivateTab(_tabs.IndexOf(opener));
    }

    void PaintDownloadsButton(Graphics g, Rectangle r)
    {
        var active = _downloads.Where(d => d.State == "en curso").ToList();
        Glyph(g, G.Download, r, active.Count > 0 ? Theme.Accent : Theme.Icon);
        if (active.Count == 0) return;
        long rec = active.Sum(d => d.Received), tot = active.Sum(d => Math.Max(d.Total, d.Received));
        float frac = tot > 0 ? rec / (float)tot : 0.1f;
        var ring = RectangleF.Inflate(r, -Sf(4), -Sf(4));
        using var bg = new Pen(Theme.Separator, Sf(2));
        using var fg = new Pen(Theme.Accent, Sf(2));
        g.DrawEllipse(bg, ring);
        g.DrawArc(fg, ring, -90, Math.Max(8, 360 * frac));
    }

    void ShowDownloadsPopup()
    {
        var anchor = _tools.FirstOrDefault(x => x.id == "descargas").r;
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        // Las de esta sesión y, si caben, las últimas de antes.
        var older = IsPrivate ? [] : Store.Downloads.Where(x => !_downloads.Any(d => d.Path == x.Path)).DistinctBy(x => x.Path).Take(6).Select(x => new Download
        {
            Path = x.Path, Name = Path.GetFileName(x.Path), Received = x.Total, Total = x.Total,
            State = x.State == "ok" && !File.Exists(x.Path) ? "borrado" : x.State,
        }).ToList();
        int rows = Math.Max(1, Math.Min(6, _downloads.Count + older.Count));
        var p = new PopupPanel(this, new Size(S(360), S(56) + rows * S(52) + S(50)));
        p.FormClosed += (_, _) => fT.Dispose();
        p.PaintContent = (g, pp) =>
        {
            int pad = S(16), w = pp.ClientSize.Width, y = S(50);
            TextRenderer.DrawText(g, "Descargas", fT, new Rectangle(pad, S(12), w, S(28)), Theme.Text, TextFormatFlags.VerticalCenter);
            if (_downloads.Count + older.Count == 0)
                TextRenderer.DrawText(g, "Aquí verás lo que descargues.", _fTab, new Rectangle(pad, y, w - pad * 2, S(40)), Theme.TextDim, TextFormatFlags.VerticalCenter);
            foreach (var d in _downloads.Concat(older).Take(rows).ToList())
            {
                var row = new Rectangle(S(6), y, w - S(12), S(48));
                var action = new Rectangle(row.Right - S(36), row.Y + S(9), S(30), S(30));
                bool hoverAction = pp.IsHover(action);
                if (pp.IsHover(row) && !hoverAction) FillRound(g, row, Theme.Hover, S(8));
                TextRenderer.DrawText(g, d.Name, _fTab, new Rectangle(pad, row.Y + S(6), w - pad * 2 - S(40), S(18)), d.State == "ok" ? Theme.Text : Theme.TextDim,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                string sub = d.State switch
                {
                    "ok" => FmtSize(d.Received) + " · Completada",
                    "cancelado" => "Cancelada",
                    "borrado" => "Ya no está en la carpeta",
                    "error" => "Error en la descarga",
                    _ => d.Total > 0 ? $"{FmtSize(d.Received)} de {FmtSize(d.Total)} · {100 * d.Received / Math.Max(1, d.Total)} %" : FmtSize(d.Received),
                };
                TextRenderer.DrawText(g, sub, _fSmall, new Rectangle(pad, row.Y + S(26), w - pad * 2 - S(40), S(16)), Theme.TextDim, TextFormatFlags.NoPadding);
                if (d.State == "en curso" && d.Total > 0)
                {
                    var bar = new Rectangle(pad, row.Bottom - S(4), w - pad * 2 - S(40), S(2));
                    using var bb = new SolidBrush(Theme.Separator); g.FillRectangle(bb, bar);
                    using var fb = new SolidBrush(Theme.Accent); g.FillRectangle(fb, bar.X, bar.Y, (int)(bar.Width * (d.Received / (double)d.Total)), bar.Height);
                }
                if (hoverAction) FillRound(g, action, Theme.Pressed, S(15));
                TextRenderer.DrawText(g, d.State == "en curso" ? "\uE711" : G.Folder, _fGlyphS, action, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                var dd = d;
                pp.Clickables.Add((action, () => { if (dd.State == "en curso") dd.Op?.Cancel(); else ShowInFolder(dd.Path); }));
                pp.Clickables.Add((row, () => { if (dd.State == "ok") { OpenFile(dd.Path); pp.Close(); } }));
                y += S(52);
            }
            var folder = new Rectangle(S(6), pp.ClientSize.Height - S(44), w - S(12), S(36));
            if (pp.IsHover(folder)) FillRound(g, folder, Theme.Hover, S(8));
            TextRenderer.DrawText(g, "Abrir la carpeta de descargas", _fTab, new Rectangle(pad, folder.Y, w, folder.Height), Theme.Accent, TextFormatFlags.VerticalCenter);
            pp.Clickables.Add((folder, () => { OpenFile(DownloadsFolder()); pp.Close(); }));
        };
        ShowPopupAt(p, anchor.IsEmpty ? _rMenu : anchor);
    }

    static string FmtSize(long b) => b < 1024 * 1024 ? $"{b / 1024.0:0.#} KB" : b < 1024L * 1024 * 1024 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";

    static string DownloadsFolder()
    {
        try
        {
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var p) == 0) { var s = Marshal.PtrToStringUni(p)!; Marshal.FreeCoTaskMem(p); return s; }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);

    static void OpenFile(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { } }
    static void ShowInFolder(string path) { try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } }

    // ================================================================== capturas

    async void Screenshot(bool fullPage)
    {
        var t = ActiveTab;
        if (t?.Core == null) return;
        try
        {
            byte[] png;
            if (!fullPage)
            {
                using var ms = new MemoryStream();
                await t.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                png = ms.ToArray();
            }
            else
            {
                var metrics = await t.Core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}");
                using var md = JsonDocument.Parse(metrics);
                var size = md.RootElement.GetProperty("cssContentSize");
                double w = size.GetProperty("width").GetDouble(), h = Math.Min(16000, size.GetProperty("height").GetDouble());
                var res = await t.Core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",
                    $"{{\"format\":\"png\",\"captureBeyondViewport\":true,\"clip\":{{\"x\":0,\"y\":0,\"width\":{w.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"height\":{h.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"scale\":1}}}}");
                using var rd = JsonDocument.Parse(res);
                png = Convert.FromBase64String(rd.RootElement.GetProperty("data").GetString()!);
            }
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Jet");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"captura-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            await File.WriteAllBytesAsync(file, png);
            using (var img = Image.FromStream(new MemoryStream(png))) Clipboard.SetImage(img);
            Toast(fullPage ? "Página completa copiada y guardada" : "Captura copiada y guardada", "Ver", () => ShowInFolder(file));
        }
        catch (Exception ex) { Toast("No se pudo hacer la captura: " + ex.Message); }
    }

    // ================================================================== modo lectura

    readonly HashSet<Tab> _readerOn = [];
    static string? _readabilityJs, _lectorJs, _pickerJs;

    async void ToggleReader()
    {
        var t = ActiveTab;
        if (t?.Core == null) return;
        if (_readerOn.Remove(t)) { t.Core.Reload(); InvalidateToolbar(); return; }
        _readabilityJs ??= await File.ReadAllTextAsync(Path.Combine(Paths.Assets, "lector", "Readability.js"));
        _lectorJs ??= await File.ReadAllTextAsync(Path.Combine(Paths.Assets, "lector", "lector.js"));
        var st = Store.Settings;
        // Colores de lectura: claros u oscuros según el modo oscuro de las webs.
        bool dark = st.Dark && !st.DarkOff.Contains(Adblock.SiteOf(t.Host));
        var prefs = $"{{\"font\":\"{st.ReaderFont}\",\"size\":{st.ReaderSize},\"width\":{st.ReaderWidth},\"accent\":\"{Theme.Hex(Theme.Accent)}\"," +
                    (dark ? "\"bg\":\"#1b1c20\",\"text\":\"#e6e6ea\",\"dim\":\"#9a9dab\"}" : "\"bg\":\"#fbf9f5\",\"text\":\"#1f1f22\",\"dim\":\"#6b6b72\"}");
        if (t.Core == null) return; // cerrada mientras se cargaba el lector
        // El modo oscuro de Jet invertiría la página de lectura: se desactiva en esta vista.
        try { t.Core.PostWebMessageAsJson("{\"t\":\"dark\",\"on\":false}"); } catch { }
        var r = await t.Core.ExecuteScriptAsync(_readabilityJs + "\n;" + _lectorJs.TrimEnd() + "(" + prefs + ");");
        if (r.Contains("ok") || r.Contains("ya")) _readerOn.Add(t);
        else Toast("Esta página no tiene un artículo que leer");
        InvalidateToolbar();
    }

    // ================================================================== vídeo flotante (imagen en imagen)

    async void TogglePip()
    {
        var t = ActiveTab;
        if (t?.Core == null) return;
        const string js = """
            (async () => {
              if (document.pictureInPictureElement) { await document.exitPictureInPicture(); return 'off'; }
              const v = [...document.querySelectorAll('video')].filter(v => v.readyState > 0)
                .sort((a, b) => b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight)[0];
              if (!v) return 'none';
              v.disablePictureInPicture = false;
              await v.requestPictureInPicture();
              return 'on';
            })()
            """;
        try
        {
            var args = JsonSerializer.Serialize(new Dictionary<string, object> { ["expression"] = js, ["awaitPromise"] = true, ["returnByValue"] = true, ["userGesture"] = true }, PerfJson.Default.DictionaryStringObject);
            var res = await t.Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            if (res.Contains("\"none\"")) Toast("No hay ningún vídeo en esta página");
        }
        catch { Toast("Este vídeo no permite verse flotante"); }
    }

    // ================================================================== vista flotante de enlaces

    GlanceForm? _glance;

    void OpenGlance(string url, Tab from)
    {
        if (_env == null) return;
        _glance?.Close();
        _glance = new GlanceForm(this, _env, url, from.Profile, IsPrivate);
        _glance.FormClosed += (_, _) => _glance = null;
        _glance.Show(this);
    }

    internal Rectangle GlanceBounds()
    {
        var c = _rContent;
        int mx = Math.Max(S(24), c.Width / 12), my = Math.Max(S(16), c.Height / 14);
        return RectangleToScreen(new Rectangle(c.X + mx, c.Y + my, c.Width - 2 * mx, c.Height - 2 * my));
    }

    internal void GlanceToTab(string url) => NewTab(url, true, ActiveTab);
    internal void GlanceToSplit(string url)
    {
        var a = ActiveTab;
        if (a == null) return;
        var n = new Tab { Url = url, SpaceId = _space, Profile = a.Profile };
        _tabs.Insert(_tabs.IndexOf(a) + 1, n);
        _active = _tabs.IndexOf(a);
        SplitWith(n);
    }

    // ================================================================== panel lateral y notas

    public const string NotesUrl = "https://jet.local/notas.html";
    static readonly WebPanel NotesPanel = new() { Title = "Notas", Url = NotesUrl };
    WebPanel? _openPanel;
    readonly List<(WebPanel? panel, Rectangle r)> _panelIcons = [];
    readonly Dictionary<string, (CoreWebView2Controller? ctl, DateTime hidden, bool suspended)> _panelViews = [];
    static readonly Dictionary<string, Bitmap> _panelFav = [];

    bool PanelBarVisible => Store.Settings.Panels.Count > 0 || _openPanel == NotesPanel;

    void LayoutPanelBar()
    {
        _panelIcons.Clear();
        // La vista del panel abierto ocupa su zona; a pantalla completa o en modo compacto no hay zona: se esconde.
        if (_openPanel != null && _panelViews.TryGetValue(_openPanel.Url, out var v) && v.ctl != null)
        {
            bool show = !_rPanel.IsEmpty;
            if (show) v.ctl.Bounds = _rPanel;
            if (v.ctl.IsVisible != show) v.ctl.IsVisible = show;
        }
        if (_rPanelBar.IsEmpty) return;
        int x = _rPanelBar.X + (_rPanelBar.Width - S(34)) / 2, y = _rPanelBar.Y + S(8);
        var list = new List<WebPanel> { NotesPanel };
        list.AddRange(Store.Settings.Panels);
        foreach (var p in list)
        {
            _panelIcons.Add((p, new Rectangle(x, y, S(34), S(34))));
            y += S(40);
        }
        _panelIcons.Add((null, new Rectangle(x, y + S(4), S(34), S(34)))); // "+" añade la web actual
    }

    void PaintPanelBar(Graphics g)
    {
        for (int i = 0; i < _panelIcons.Count; i++)
        {
            var (p, r) = _panelIcons[i];
            bool open = p != null && _openPanel?.Url == p.Url;
            if (open || (_hover.Kind == HitKind.PanelIcon && _hover.Index == i)) FillRound(g, r, open ? Theme.Pressed : Theme.Hover, S(8));
            if (p == null) { Glyph(g, G.Add, r, Theme.TextDim); continue; }
            if (p == NotesPanel) { Glyph(g, G.Note, r, open ? Theme.Accent : Theme.Icon); continue; }
            if (_panelFav.TryGetValue(p.Url, out var fav))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(fav, new Rectangle(r.X + (r.Width - S(18)) / 2, r.Y + (r.Height - S(18)) / 2, S(18), S(18)));
            }
            else
            {
                var letter = (p.Title.Length > 0 ? p.Title : new Uri(p.Url).Host.Replace("www.", ""))[..1].ToUpperInvariant();
                TextRenderer.DrawText(g, letter, _fTab, r, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    void TogglePanel(int i)
    {
        if (i < 0 || i >= _panelIcons.Count) return;
        var p = _panelIcons[i].panel;
        if (p == null)
        {
            // Añadir la web actual como panel
            var t = ActiveTab;
            if (t == null || t.IsNewTab || t.IsInternal) { Toast("Abre la web que quieras fijar y pulsa +"); return; }
            Store.Settings.Panels.Add(new WebPanel { Title = t.Title, Url = t.Core?.Source ?? t.Url });
            Store.SaveSettingsSoon();
            BroadcastSettings();
            TogglePanelByUrl(Store.Settings.Panels[^1]);
            return;
        }
        TogglePanelByUrl(p);
    }

    async void TogglePanelByUrl(WebPanel p)
    {
        if (_openPanel?.Url == p.Url) { HidePanel(); return; }
        HidePanel();
        _openPanel = p;
        LayoutChrome();
        Invalidate();
        if (_env == null) return;
        if (!_panelViews.TryGetValue(p.Url, out var v) || v.ctl == null)
        {
            var co = _env.CreateCoreWebView2ControllerOptions();
            co.ScriptLocale = "es-ES";
            if (IsPrivate) co.IsInPrivateModeEnabled = true;
            var ctl = await _env.CreateCoreWebView2ControllerAsync(Handle, co);
            ctl.DefaultBackgroundColor = Theme.Content;
            var core = ctl.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            if (p.Mobile)
                core.Settings.UserAgent = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/" + ChromeMajor + ".0.0.0 Mobile Safari/537.36";
            core.NewWindowRequested += (_, e) => { e.Handled = true; var u = e.Uri; BeginInvoke(() => NewTab(u, true)); };
            core.FaviconChanged += async (_, _) =>
            {
                try
                {
                    using var s = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                    if (s == null || s.Length == 0) return;
                    using var img = Image.FromStream(s);
                    _panelFav[p.Url] = new Bitmap(img, S(18), S(18));
                    if (!_rPanelBar.IsEmpty) Invalidate(_rPanelBar);
                }
                catch { }
            };
            if (IsDisposed || _openPanel?.Url != p.Url || _panelViews.TryGetValue(p.Url, out var other) && other.ctl != null) { ctl.Close(); return; }
            var tab = WireExternal(ctl, ""); // escudos y modo oscuro también en los paneles
            _ = NavigateTab(tab, p.Url);
            v = (ctl, DateTime.MaxValue, false);
            _panelViews[p.Url] = v;
        }
        v.ctl!.Bounds = _rPanel;
        v.ctl.IsVisible = !_rPanel.IsEmpty;
        if (v.suspended) { try { v.ctl.CoreWebView2.Resume(); } catch { } }
        _panelViews[p.Url] = (v.ctl, DateTime.MaxValue, false);
        v.ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    void HidePanel()
    {
        if (_openPanel == null) return;
        if (_panelViews.TryGetValue(_openPanel.Url, out var v) && v.ctl != null)
        {
            v.ctl.IsVisible = false;
            _panelViews[_openPanel.Url] = (v.ctl, DateTime.UtcNow, false);
        }
        _openPanel = null;
        LayoutChrome();
        Invalidate();
    }

    /// <summary>Paneles cerrados: se duermen a los 2 min y se descargan a los 15 (como las pestañas, pero antes).</summary>
    async void SleepPanels()
    {
        foreach (var (url, v) in _panelViews.ToList())
        {
            if (v.ctl == null || v.hidden == DateTime.MaxValue) continue;
            var idle = DateTime.UtcNow - v.hidden;
            if (idle > TimeSpan.FromMinutes(15)) { CloseView(v.ctl); _panelViews.Remove(url); }
            else if (idle > TimeSpan.FromMinutes(2) && !v.suspended)
            {
                try { if (await v.ctl.CoreWebView2.TrySuspendAsync()) _panelViews[url] = (v.ctl, v.hidden, true); } catch { }
            }
        }
    }

    void ShowPanelMenu(int i, Point at)
    {
        if (i < 0 || i >= _panelIcons.Count || _panelIcons[i].panel is not { } p || p == NotesPanel) return;
        var m = NewMenu();
        m.Items.Add(MenuItem("Recargar", () => { if (_panelViews.TryGetValue(p.Url, out var v)) v.ctl?.CoreWebView2.Reload(); }));
        m.Items.Add(MenuItem((p.Mobile ? "✓  " : "     ") + "Versión para móvil", () =>
        {
            p.Mobile = !p.Mobile; Store.SaveSettingsSoon();
            if (_panelViews.Remove(p.Url, out var v)) v.ctl?.Close();
            if (_openPanel?.Url == p.Url) { _openPanel = null; TogglePanelByUrl(p); }
        }));
        m.Items.Add(MenuItem("Quitar del panel", () =>
        {
            if (_openPanel?.Url == p.Url) HidePanel();
            if (_panelViews.Remove(p.Url, out var v)) v.ctl?.Close();
            Store.Settings.Panels.Remove(p); Store.SaveSettingsSoon(); BroadcastSettings();
            LayoutChrome(); Invalidate();
        }));
        ShowMenu(m, at);
    }

    void DragPanelEdge(int mouseX)
    {
        bool right = Store.Settings.PanelSide != "izquierda";
        int edge = right ? _rPanel.Right : _rPanel.X;
        int w = right ? edge - mouseX : mouseX - edge;
        Store.Settings.PanelWidth = Math.Clamp((int)(w * 96f / DeviceDpi), 260, 720);
        LayoutChrome();
        Invalidate();
    }

    // ================================================================== ventana privada

    void OpenPrivateWindow(string? url = null)
    {
        var f = new MainForm(url, isPrivate: true);
        f.Show();
    }

    // ================================================================== información del sitio y permisos

    static readonly (string key, string name)[] PermKeys =
    [
        ("camera", "Cámara"), ("microphone", "Micrófono"), ("location", "Ubicación"), ("notifications", "Notificaciones"),
        ("javascript", "JavaScript"), ("popups", "Ventanas emergentes"), ("autoplay", "Reproducción automática"),
    ];

    static string PermLabel(string v) => v switch { "allow" => "Permitir", "block" => "Bloquear", _ => "Preguntar" };

    void ShowSiteInfoPopup()
    {
        var t = ActiveTab;
        if (t == null || t.IsNewTab) return;
        var site = Adblock.SiteOf(t.Host);
        if (site.Length == 0) return;
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var p = new PopupPanel(this, new Size(S(340), S(110) + PermKeys.Length * S(36) + S(96)));
        bool changed = false;
        p.FormClosed += (_, _) => { fT.Dispose(); if (changed) Toast("Recarga la página para aplicar los cambios", "Recargar", () => t.Core?.Reload()); };
        p.PaintContent = (g, pp) =>
        {
            int pad = S(18), w = pp.ClientSize.Width;
            bool secure = t.Url.StartsWith("https://", StringComparison.Ordinal);
            TextRenderer.DrawText(g, site, fT, new Rectangle(pad, S(14), w - pad * 2, S(26)), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, secure ? "🔒  La conexión es segura" : "⚠  La conexión no es segura", _fSmall, new Rectangle(pad, S(42), w, S(20)), secure ? Theme.TextDim : Color.FromArgb(255, 170, 60), TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Permisos", _fSmall, new Rectangle(pad, S(76), w, S(20)), Theme.TextDim, TextFormatFlags.NoPadding);
            int y = S(98);
            var perms = Store.Settings.SitePerms.GetValueOrDefault(site) ?? [];
            foreach (var (key, name) in PermKeys)
            {
                var row = new Rectangle(S(8), y, w - S(16), S(34));
                if (pp.IsHover(row)) FillRound(g, row, Theme.Hover, S(8));
                var val = perms.GetValueOrDefault(key, "ask");
                TextRenderer.DrawText(g, name, _fTab, new Rectangle(pad, y, w, row.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, PermLabel(val), _fTab, new Rectangle(w - pad - S(120), y, S(120), row.Height),
                    val == "block" ? Color.FromArgb(255, 120, 110) : val == "allow" ? Theme.Accent : Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                var k = key;
                pp.Clickables.Add((row, () =>
                {
                    var cur = (Store.Settings.SitePerms.GetValueOrDefault(site) ?? []).GetValueOrDefault(k, "ask");
                    SetSitePerm(site, k, cur switch { "ask" => "allow", "allow" => "block", _ => "ask" });
                    changed = true;
                }));
                y += S(36);
            }
            y += S(8);
            using (var sp = new Pen(Theme.PopupBorder)) g.DrawLine(sp, pad, y, w - pad, y);
            var clear = new Rectangle(S(8), y + S(8), w - S(16), S(34));
            if (pp.IsHover(clear)) FillRound(g, clear, Theme.Hover, S(8));
            TextRenderer.DrawText(g, "Borrar cookies y datos de este sitio", _fTab, new Rectangle(pad, clear.Y, w, clear.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            pp.Clickables.Add((clear, () => { ClearSiteData(site); pp.Close(); Toast("Datos de " + site + " borrados", "Recargar", () => t.Core?.Reload()); }));
            var more = new Rectangle(S(8), clear.Bottom + S(2), w - S(16), S(34));
            if (pp.IsHover(more)) FillRound(g, more, Theme.Hover, S(8));
            TextRenderer.DrawText(g, "Más ajustes del sitio (estilo propio, bloqueo…)", _fTab, new Rectangle(pad, more.Y, w, more.Height), Theme.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            pp.Clickables.Add((more, () => { pp.Close(); OpenInternal("ajustes.html#sitios"); }));
        };
        ShowPopupAt(p, _rSiteInfo);
    }

    void SetSitePerm(string site, string key, string value)
    {
        var map = Store.Settings.SitePerms;
        if (!map.TryGetValue(site, out var perms)) map[site] = perms = [];
        if (value == "ask") perms.Remove(key); else perms[key] = value;
        if (perms.Count == 0) map.Remove(site);
        Store.SaveSettingsSoon();
        foreach (var w in Windows) foreach (var t in w._tabs.Where(t => Adblock.SiteOf(t.Host) == site)) t.SiteScriptHost = "";
    }

    string SitePerm(string host, string key) =>
        Store.Settings.SitePerms.GetValueOrDefault(Adblock.SiteOf(host))?.GetValueOrDefault(key, "ask") ?? "ask";

    async void ClearSiteData(string site)
    {
        if (site.Length == 0) return;
        var core = (ActiveTab?.Core ?? _tabs.FirstOrDefault(t => t.Core != null)?.Core); // el perfil del espacio en uso
        if (core == null) return;
        foreach (var origin in new[] { "https://" + site, "https://www." + site, "http://" + site })
        {
            try { await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", $"{{\"origin\":\"{origin}\",\"storageTypes\":\"all\"}}"); } catch { }
        }
        try
        {
            var cm = core.CookieManager;
            foreach (var c in await cm.GetCookiesAsync("")) // todas: también las de sus subdominios (cuenta., m., api.…)
            {
                var d = c.Domain.TrimStart('.');
                if (d.Equals(site, StringComparison.OrdinalIgnoreCase) || d.EndsWith("." + site, StringComparison.OrdinalIgnoreCase)) cm.DeleteCookie(c);
            }
        }
        catch { }
    }

    // ================================================================== bloquear un elemento

    Tab? _pickingIn; // solo la página donde se ha pedido puede proponer una regla

    async void StartPicker()
    {
        var t = ActiveTab;
        if (t?.Core == null || t.IsNewTab || t.IsInternal) return;
        _pickingIn = t;
        _pickerJs ??= await File.ReadAllTextAsync(Path.Combine(Paths.Assets, "picker.js"));
        if (t.Core == null) return;
        await t.Core.ExecuteScriptAsync(_pickerJs.TrimEnd() + "(\"" + Theme.Hex(Theme.Accent) + "\");");
        t.Controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    // ================================================================== avisos breves

    Toaster? _toast;
    void Toast(string text, string? action = null, Action? onAction = null)
    {
        _toast ??= new Toaster(this);
        var c = _rContent.IsEmpty ? ClientRectangle : _rContent;
        _toast.ShowText(text, action, onAction, RectangleToScreen(c));
    }

    // ================================================================== páginas internas

    void OpenInternal(string page)
    {
        var url = "https://jet.local/" + page;
        var path = url.Split('#')[0];
        var existing = _tabs.FirstOrDefault(t => t.SpaceId == _space && (t.Core?.Source ?? t.Url).Split('#')[0] == path);
        if (existing != null)
        {
            ActivateTab(_tabs.IndexOf(existing));
            if (url.Contains('#')) _ = existing.Core?.ExecuteScriptAsync($"location.hash={JsonSerializer.Serialize("#" + url.Split('#')[1], StoreJson.Default.String)}");
            return;
        }
        if (ActiveTab is { IsNewTab: true }) Navigate(url); else NewTab(url, true);
    }

    // ================================================================== entrada de texto rápida

    void ShowInputPopup(string title, string initial, Rectangle anchor, Action<string> ok)
    {
        var p = new PopupPanel(this, new Size(S(300), S(104)));
        var box = new TextBox { Text = initial, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Font = _fUrl, Bounds = new Rectangle(S(16), S(46), S(268), S(28)) };
        p.Controls.Add(box);
        bool done = false;
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; done = true; ok(box.Text); p.Close(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; done = true; p.Close(); } // Esc: sin cambios
        };
        p.FormClosed += (_, _) => { if (!done) ok(box.Text); };
        p.PaintContent = (g, pp) => TextRenderer.DrawText(g, title, _fTab, new Rectangle(S(16), S(12), S(268), S(26)), Theme.Text, TextFormatFlags.VerticalCenter);
        ShowPopupAt(p, anchor);
        box.Focus(); box.SelectAll();
    }
}

/// <summary>Vista flotante de un enlace (Alt+clic): se ve encima de la página sin abrir pestaña.</summary>
sealed class GlanceForm : Form
{
    readonly MainForm _owner;
    readonly CoreWebView2Environment _env;
    readonly string _profile;
    readonly bool _private;
    string _url;
    CoreWebView2Controller? _ctl;
    Rectangle _rOpen, _rSplit, _rClose;
    int _hover = -1;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public GlanceForm(MainForm owner, CoreWebView2Environment env, string url, string profile, bool isPrivate)
    {
        _owner = owner; _env = env; _url = url; _profile = profile; _private = isPrivate;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Popup;
        KeyPreview = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Bounds = owner.GlanceBounds();
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }
    int Bar => _owner.S(40);

    public void Reposition() { if (!IsDisposed) { Bounds = _owner.GlanceBounds(); Layout2(); } }

    void Layout2()
    {
        int b = _owner.S(30), y = (Bar - b) / 2, x = ClientSize.Width - _owner.S(8);
        _rClose = new Rectangle(x - b, y, b, b);
        _rSplit = new Rectangle(_rClose.X - _owner.S(4) - b, y, b, b);
        _rOpen = new Rectangle(_rSplit.X - _owner.S(4) - b, y, b, b);
        if (_ctl != null) _ctl.Bounds = new Rectangle(0, Bar, ClientSize.Width, ClientSize.Height - Bar);
        Invalidate();
    }

    protected override async void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int border = ColorTranslator.ToWin32(Theme.Accent); DwmSetWindowAttribute(Handle, 34, ref border, 4);
        Layout2();
        try
        {
            var co = _env.CreateCoreWebView2ControllerOptions();
            co.ScriptLocale = "es-ES";
            if (_profile.Length > 0) co.ProfileName = _profile;
            if (_private) co.IsInPrivateModeEnabled = true;
            _ctl = await _env.CreateCoreWebView2ControllerAsync(Handle, co);
            if (IsDisposed) { _ctl.Close(); return; }
            _ctl.DefaultBackgroundColor = Theme.Content;
            var core = _ctl.CoreWebView2;
            core.SourceChanged += (_, _) => { _url = core.Source; Invalidate(); };
            core.DocumentTitleChanged += (_, _) => Invalidate();
            core.NewWindowRequested += (_, a) => { a.Handled = true; var u = a.Uri; BeginInvoke(() => _owner.GlanceToTab(u)); };
            core.WindowCloseRequested += (_, _) => BeginInvoke(Close);
            Layout2();
            var tab = _owner.WireExternal(_ctl, _profile); // escudos, modo oscuro y estilos, como en una pestaña
            _ctl.AcceleratorKeyPressed += (_, a) =>
            {
                // Esc cierra la vista (si hay un vídeo a pantalla completa, primero sale de él).
                if ((Keys)a.VirtualKey == Keys.Escape && a.KeyEventKind == CoreWebView2KeyEventKind.KeyDown && !core.ContainsFullScreenElement) { a.Handled = true; BeginInvoke(Close); }
            };
            await _owner.NavigateExternal(tab, _url);
            if (IsDisposed) return;
            _ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        catch { if (!IsDisposed) Close(); }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Layout2(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); BeginInvoke(() => { if (!IsDisposed && Form.ActiveForm == _owner) Close(); }); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Popup);
        using var f = new Font("Segoe UI", _owner.S(13), GraphicsUnit.Pixel);
        using var gf = new Font("Segoe MDL2 Assets", _owner.S(14), GraphicsUnit.Pixel);
        var title = _ctl?.CoreWebView2?.DocumentTitle is { Length: > 0 } t ? t : _url;
        TextRenderer.DrawText(g, title, f, new Rectangle(_owner.S(14), 0, _rOpen.X - _owner.S(20), Bar), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        void Btn(Rectangle r, string glyph, int i)
        {
            if (_hover == i) { using var b = new SolidBrush(Theme.Hover); g.FillEllipse(b, r); }
            TextRenderer.DrawText(g, glyph, gf, r, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Btn(_rOpen, "\uE8A7", 0); Btn(_rSplit, G.Tiles, 1); Btn(_rClose, "\uE711", 2);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = _rOpen.Contains(e.Location) ? 0 : _rSplit.Contains(e.Location) ? 1 : _rClose.Contains(e.Location) ? 2 : -1;
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_rOpen.Contains(e.Location)) { _owner.GlanceToTab(_url); Close(); }
        else if (_rSplit.Contains(e.Location)) { _owner.GlanceToSplit(_url); Close(); }
        else if (_rClose.Contains(e.Location)) Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _owner.CloseView(_ctl); _ctl = null; base.OnFormClosed(e); }
}

/// <summary>Aviso breve abajo en el centro (sin robar el foco). Se va solo.</summary>
sealed class Toaster : Form
{
    readonly MainForm _owner;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2800 };
    string _text = "";
    string? _action;
    Action? _onAction;
    Rectangle _rAction;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public Toaster(MainForm owner)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        _timer.Tick += (_, _) => { _timer.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; cp.ClassStyle |= 0x20000; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); }

    public void ShowText(string text, string? action, Action? onAction, Rectangle area)
    {
        _text = text; _action = action; _onAction = onAction;
        using var f = new Font("Segoe UI", _owner.S(13), GraphicsUnit.Pixel);
        int tw = TextRenderer.MeasureText(text, f).Width, aw = action != null ? TextRenderer.MeasureText(action, f).Width + _owner.S(20) : 0;
        int w = Math.Min(area.Width - _owner.S(40), tw + aw + _owner.S(36)), h = _owner.S(40);
        Bounds = new Rectangle(area.X + (area.Width - w) / 2, area.Bottom - h - _owner.S(24), w, h);
        _rAction = action != null ? new Rectangle(w - aw - _owner.S(8), 0, aw, h) : Rectangle.Empty;
        BackColor = Theme.Popup;
        Invalidate();
        if (!Visible) Show(_owner);
        _timer.Stop(); _timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Popup);
        using var f = new Font("Segoe UI", _owner.S(13), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, _text, f, new Rectangle(_owner.S(16), 0, ClientSize.Width - _rAction.Width - _owner.S(20), ClientSize.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (_action != null) TextRenderer.DrawText(g, _action, f, _rAction, Theme.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_rAction.Contains(e.Location)) _onAction?.Invoke();
        Hide();
    }
}
