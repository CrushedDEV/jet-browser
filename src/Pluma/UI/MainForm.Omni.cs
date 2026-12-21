using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Sugerencias de la barra de direcciones: pestañas abiertas, marcadores e historial. Todo sale del equipo: nada se envía mientras escribes.</summary>
partial class MainForm
{
    internal sealed record Suggestion(string Glyph, string Title, string Sub, string? Url, Action Run, bool CanForget = false);

    SuggestForm? _suggest;

    /// <summary>Lo que ha escrito el usuario (sin la parte autocompletada, que va seleccionada).</summary>
    string TypedText => _url.SelectionLength > 0 && _url.SelectionStart + _url.SelectionLength == _url.TextLength ? _url.Text[.._url.SelectionStart] : _url.Text;

    void UpdateSuggestions()
    {
        var typed = TypedText.Trim();
        if (!_editing || typed.Length == 0) { HideSuggestions(); return; }
        var items = BuildSuggestions(typed);
        _suggest ??= new SuggestForm(this);
        var r = RectangleToScreen(_rOmni);
        _suggest.ShowItems(items, new Point(r.X, r.Bottom + S(4)), r.Width);
    }

    void HideSuggestions() => _suggest?.HideList();

    List<Suggestion> BuildSuggestions(string typed)
    {
        var list = new List<Suggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // La primera fila es siempre lo que hará Intro.
        var shown = _url.Text.Trim();
        if (Resolve(shown) is { } target)
        {
            bool search = IsSearch(shown);
            list.Add(new(search ? "\uE721" : "\uE774", search ? shown : Store.Bare(target).TrimEnd('/'), search ? "Buscar con " + SearchName : "Ir a la web", null, () => Navigate(target)));
            if (!search)
            {
                seen.Add(Store.Bare(target).TrimEnd('/'));
                if (!typed.Contains('/') && !typed.Contains(':')) list.Add(new("\uE721", typed, "Buscar con " + SearchName, null, () => Navigate(SearchUrl(typed))));
            }
        }
        var words = Fold(typed).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Match(string a, string b) { var h = Fold(a) + " " + b.ToLowerInvariant(); return words.All(h.Contains); }

        foreach (var t in _tabs.Where(t => t != ActiveTab && !t.IsNewTab && Match(t.Title, t.Url)).OrderByDescending(t => t.LastActive).Take(2))
        {
            var tab = t;
            if (seen.Add(Store.Bare(t.Url).TrimEnd('/')))
                list.Add(new("\uE8A7", t.Title, "Cambiar a esta pestaña", null, () => ActivateTab(_tabs.IndexOf(tab))));
        }
        foreach (var b in Store.AllLinks().Where(b => b.Url != null && Match(b.Title, b.Url)).Take(3))
            if (seen.Add(Store.Bare(b.Url!).TrimEnd('/')))
                list.Add(new(G.StarFill, b.Title.Length > 0 ? b.Title : b.Url!, Store.Bare(b.Url!).TrimEnd('/'), b.Url, () => Navigate(b.Url!)));
        if (!IsPrivate)
            foreach (var h in Store.Suggest(typed, 8))
                if (seen.Add(Store.Bare(h.Url).TrimEnd('/')))
                    list.Add(new("\uE81C", h.Title.Length > 0 ? h.Title : Store.Bare(h.Url), Store.Bare(h.Url).TrimEnd('/'), h.Url, () => Navigate(h.Url), CanForget: true));
        return list.Take(8).ToList();
    }

    /// <summary>Flechas, Intro y Mayús+Supr dentro de la lista. True si la tecla ya está atendida.</summary>
    bool SuggestionKey(KeyEventArgs e)
    {
        if (_suggest is not { Visible: true } s) return false;
        switch (e.KeyCode)
        {
            case Keys.Down or Keys.Up:
                s.Move(e.KeyCode == Keys.Down ? 1 : -1);
                if (s.Selected is { } it)
                {
                    _suppressComplete = true;
                    _url.Text = it.Url ?? it.Title;
                    _suppressComplete = false;
                    _url.Select(_url.TextLength, 0);
                }
                return true;
            case Keys.Enter when s.Index > 0 && !e.Alt && s.Selected is { } go:
                RunSuggestion(go);
                return true;
            case Keys.Delete when e.Shift && s.Selected is { CanForget: true, Url: { } url }:
                Store.DeleteHistory([url]);
                s.RemoveSelected();
                return true;
        }
        return false;
    }

    internal void RunSuggestion(Suggestion it)
    {
        EndEdit();
        it.Run();
        ActiveTab?.Controller?.MoveFocus(Microsoft.Web.WebView2.Core.CoreWebView2MoveFocusReason.Programmatic);
    }

    // ------------------------------------------------------------------ ¿dirección o búsqueda?

    // Terminaciones de archivo que no son dominios: "node.js" o "datos.json" son búsquedas.
    static readonly HashSet<string> _notTlds = new(StringComparer.OrdinalIgnoreCase)
        { "js", "ts", "tsx", "jsx", "json", "txt", "exe", "dll", "css", "html", "htm", "php", "xml", "jpg", "jpeg", "png", "gif", "webp", "java", "cpp", "yml", "yaml", "csv", "docx", "xlsx" };

    [GeneratedRegex(@"^(?:[^\s/@:]+@)?([\w\-]+(?:\.[\w\-]+)*\.([a-z]{2,}|xn--[a-z0-9\-]+))(:\d+)?([/?#].*)?$", RegexOptions.IgnoreCase)] private static partial Regex HostRx();
    [GeneratedRegex(@"^(localhost|\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}|\[[0-9a-f:]+\])(:\d+)?([/?#].*)?$", RegexOptions.IgnoreCase)] private static partial Regex LocalRx();
    [GeneratedRegex(@"^[\w\-]+:\d{2,5}(/.*)?$")] private static partial Regex HostPortRx();
    [GeneratedRegex(@"^[a-z]:[\\/]", RegexOptions.IgnoreCase)] private static partial Regex DiskRx();

    bool IsSearch(string s) => Resolve(s) is { } t && t == SearchUrl(s.Trim());

    string? Resolve(string input)
    {
        var s = input.Trim();
        if (s.Length == 0) return null;
        if (s.StartsWith("jet://", StringComparison.OrdinalIgnoreCase))
            return "https://jet.local/" + s[6..].Trim('/') + ".html";
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(s, UriKind.Absolute, out _) ? s : SearchUrl(s);
        if (Regex.IsMatch(s, "^(about|edge|file|data|view-source|chrome-extension|blob):", RegexOptions.IgnoreCase)) return s;
        if (DiskRx().IsMatch(s)) { try { return new Uri(s).AbsoluteUri; } catch { return SearchUrl(s); } }
        if (s.Contains(' ')) return SearchUrl(s);
        if (LocalRx().IsMatch(s)) return "http://" + s;
        if (HostRx().Match(s) is { Success: true } m && !_notTlds.Contains(m.Groups[2].Value)) return "https://" + s;
        if (HostPortRx().IsMatch(s)) return "http://" + s; // un equipo de la red: "nas:5000"
        return SearchUrl(s);
    }
}

/// <summary>Lista bajo la barra de direcciones. Nunca coge el foco: se sigue escribiendo mientras se ve.</summary>
sealed class SuggestForm : Form
{
    readonly MainForm _owner;
    List<MainForm.Suggestion> _items = [];
    public int Index { get; private set; }
    Font? _fT, _fS, _fG;
    int _dpi;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public SuggestForm(MainForm owner)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; cp.ClassStyle |= 0x20000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int off = 1; DwmSetWindowAttribute(Handle, 3, ref off, 4); // sin animación de entrada: aparece al momento
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
        base.WndProc(ref m);
    }

    int RowH => _owner.S(38);
    int Pad => _owner.S(6);
    public MainForm.Suggestion? Selected => Index >= 0 && Index < _items.Count ? _items[Index] : null;

    public void ShowItems(List<MainForm.Suggestion> items, Point at, int width)
    {
        _items = items;
        Index = 0;
        if (items.Count == 0) { HideList(); return; }
        BackColor = Theme.Popup;
        if (IsHandleCreated) { int border = ColorTranslator.ToWin32(Theme.PopupBorder); DwmSetWindowAttribute(Handle, 34, ref border, 4); }
        var b = new Rectangle(at.X, at.Y, width, items.Count * RowH + Pad * 2);
        if (Bounds != b) Bounds = b;
        Invalidate();
        if (!Visible) Show(_owner);
    }

    public void HideList() { if (Visible) Hide(); _items = []; }

    public new void Move(int d) { if (_items.Count == 0) return; Index = (Index + d + _items.Count) % _items.Count; Invalidate(); }

    public void RemoveSelected()
    {
        if (Selected == null) return;
        _items.RemoveAt(Index);
        Index = Math.Min(Index, _items.Count - 1);
        if (_items.Count == 0) { HideList(); return; }
        Height = _items.Count * RowH + Pad * 2;
        Invalidate();
    }

    int RowAt(Point p) { int i = (p.Y - Pad) / RowH; return p.Y >= Pad && i < _items.Count ? i : -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (RowAt(e.Location) is >= 0 and var i && i != Index) { Index = i; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && RowAt(e.Location) is >= 0 and var i) _owner.RunSuggestion(_items[i]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Popup);
        if (_fT == null || _dpi != _owner.DeviceDpi)
        {
            _dpi = _owner.DeviceDpi;
            DisposeFonts();
            _fT = new Font("Segoe UI", _owner.S(13.5f), GraphicsUnit.Pixel);
            _fS = new Font("Segoe UI", _owner.S(12), GraphicsUnit.Pixel);
            _fG = new Font("Segoe MDL2 Assets", _owner.S(14), GraphicsUnit.Pixel);
        }
        const TextFormatFlags F = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        for (int i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            var row = new Rectangle(Pad, Pad + i * RowH, ClientSize.Width - Pad * 2, RowH - _owner.S(2));
            if (i == Index)
            {
                using var gp = Icons.RoundRect(row, _owner.S(8));
                using var b = new SolidBrush(Theme.Hover);
                g.FillPath(b, gp);
            }
            TextRenderer.DrawText(g, it.Glyph, _fG, new Rectangle(row.X + _owner.S(4), row.Y, _owner.S(30), row.Height), Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            int x = row.X + _owner.S(40), max = row.Right - _owner.S(12) - x;
            // El título, y a continuación la dirección en gris.
            int tw = Math.Min(TextRenderer.MeasureText(g, it.Title, _fT, new Size(int.MaxValue, row.Height), F).Width + _owner.S(2), it.Sub.Length > 0 ? Math.Max(max * 6 / 10, max - _owner.S(180)) : max);
            TextRenderer.DrawText(g, it.Title, _fT, new Rectangle(x, row.Y, tw, row.Height), Theme.Text, F);
            if (it.Sub.Length > 0 && max - tw > _owner.S(30))
                TextRenderer.DrawText(g, it.Sub, _fS, new Rectangle(x + tw + _owner.S(12), row.Y, max - tw - _owner.S(12), row.Height), it.Url != null ? Theme.Accent : Theme.TextDim, F);
        }
    }

    void DisposeFonts() { _fT?.Dispose(); _fS?.Dispose(); _fG?.Dispose(); }
    protected override void Dispose(bool disposing) { if (disposing) DisposeFonts(); base.Dispose(disposing); }
}
