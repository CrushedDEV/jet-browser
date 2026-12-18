using System.Net;
using System.Text;
using System.Text.Json;

namespace Pluma.Core;

/// <summary>Importa marcadores de otros navegadores instalados y los exporta a HTML (formato Netscape).</summary>
public static class Import
{
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    // Navegadores Chromium: archivo "Bookmarks" (JSON) del perfil por defecto.
    static readonly (string id, string name, string file)[] Chromium =
    [
        ("chrome", "Google Chrome", Path.Combine(Local, @"Google\Chrome\User Data\Default\Bookmarks")),
        ("edge", "Microsoft Edge", Path.Combine(Local, @"Microsoft\Edge\User Data\Default\Bookmarks")),
        ("brave", "Brave", Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data\Default\Bookmarks")),
        ("vivaldi", "Vivaldi", Path.Combine(Local, @"Vivaldi\User Data\Default\Bookmarks")),
        ("opera", "Opera", Path.Combine(Roaming, @"Opera Software\Opera Stable\Default\Bookmarks")),
        ("operagx", "Opera GX", Path.Combine(Roaming, @"Opera Software\Opera GX Stable\Default\Bookmarks")),
    ];

    public static List<(string id, string name)> Sources()
    {
        var list = Chromium.Where(c => File.Exists(c.file) || File.Exists(Alt(c.file))).Select(c => (c.id, c.name)).ToList();
        if (FirefoxBackup() != null) list.Add(("firefox", "Firefox"));
        return list;
    }

    static string Alt(string defaultFile) => defaultFile.Replace(@"\Default\", @"\Profile 1\");

    const string BarTag = "__barra";

    /// <summary>
    /// Importa como Chrome: la barra del otro navegador se suma a la barra de Jet y el resto va a
    /// "Otros marcadores › Importados de …". Nunca duplica: se salta toda dirección que ya esté guardada.
    /// Devuelve cuántos enlaces nuevos se han añadido.
    /// </summary>
    public static int Run(string from)
    {
        var folder = Load(from);
        var seen = Store.AllLinks().Select(l => l.Url).Where(u => u != null).ToHashSet(StringComparer.Ordinal)!;
        int added = 0;
        var bar = folder.Children!.FirstOrDefault(c => c.Id == BarTag);
        if (bar != null)
        {
            folder.Children!.Remove(bar);
            foreach (var c in bar.Children ?? [])
                if (KeepNew(c, seen, ref added) is { } n) Store.BookmarkBar.Children!.Add(n);
        }
        if (KeepNew(folder, seen, ref added) is { } rest)
            Store.Bookmarks.Children!.First(c => c.Id == "otros").Children!.Add(rest);
        Store.SaveBookmarks();
        return added;
    }

    static BookmarkNode Load(string from)
    {
        if (from == "firefox") return FromFirefox();
        var src = Chromium.FirstOrDefault(c => c.id == from);
        if (src.file == null) throw new InvalidOperationException("Navegador desconocido.");
        var file = File.Exists(src.file) ? src.file : Alt(src.file);
        return FromChromium(File.ReadAllText(file), src.name);
    }

    public static string NameOf(string from) =>
        from == "firefox" ? "Firefox" : Chromium.FirstOrDefault(c => c.id == from).name ?? from;

    /// <summary>Lo que hay para importar: la barra y el resto, marcando lo que ya está guardado en Jet.</summary>
    public static (List<BookmarkNode> bar, List<BookmarkNode> other, HashSet<string> have) Preview(string from)
    {
        var folder = Load(from);
        var bar = folder.Children!.FirstOrDefault(c => c.Id == BarTag);
        if (bar != null) folder.Children!.Remove(bar);
        var have = new HashSet<string>(Store.AllLinks().Select(l => l.Url!).Where(u => u != null), StringComparer.Ordinal);
        return (bar?.Children ?? [], folder.Children ?? [], have);
    }

    /// <summary>Importa lo que el usuario ha elegido y ordenado (sin duplicar nunca lo ya guardado).</summary>
    public static int RunSelected(string from, List<BookmarkNode> bar, List<BookmarkNode> other)
    {
        var seen = Store.AllLinks().Select(l => l.Url).Where(u => u != null).ToHashSet(StringComparer.Ordinal)!;
        int added = 0;
        void Fresh(BookmarkNode n) { n.Id = NewId(); if (n.Type != "link") { n.Type = "folder"; n.Url = null; } foreach (var c in n.Children ?? []) Fresh(c); }
        foreach (var n in bar) { Fresh(n); if (KeepNew(n, seen!, ref added) is { } k) Store.BookmarkBar.Children!.Add(k); }
        var folder = new BookmarkNode { Id = NewId(), Type = "folder", Title = "Importados de " + NameOf(from), Children = [] };
        foreach (var n in other) { Fresh(n); if (KeepNew(n, seen!, ref added) is { } k) folder.Children.Add(k); }
        if (folder.Children.Count > 0) Store.Bookmarks.Children!.First(c => c.Id == "otros").Children!.Add(folder);
        Store.SaveBookmarks();
        return added;
    }

    /// <summary>Quita del árbol los enlaces ya guardados (y las carpetas que se quedan vacías).</summary>
    internal static BookmarkNode? KeepNew(BookmarkNode n, HashSet<string?> seen, ref int added)
    {
        if (n.Type == "link")
        {
            if (string.IsNullOrEmpty(n.Url) || !seen.Add(n.Url)) return null;
            added++;
            return n;
        }
        var kept = new List<BookmarkNode>();
        foreach (var c in n.Children ?? []) if (KeepNew(c, seen, ref added) is { } k) kept.Add(k);
        n.Children = kept;
        return kept.Count > 0 ? n : null;
    }

    /// <summary>
    /// Arreglo, una sola vez, de importaciones hechas con la versión anterior: todo iba a "Otros marcadores"
    /// (con la barra dentro) y, si se importaba dos veces, quedaba duplicado.
    /// </summary>
    public static bool RepairOldImports(BookmarkNode root)
    {
        var bar = root.Children?.FirstOrDefault(c => c.Id == "barra");
        var otros = root.Children?.FirstOrDefault(c => c.Id == "otros");
        if (bar?.Children == null || otros?.Children == null) return false;
        var imports = otros.Children.Where(c => c.Type == "folder" && c.Title.StartsWith("Importados de ", StringComparison.Ordinal)).ToList();
        if (imports.Count == 0) return false;
        var seen = Store.AllLinks(bar).Select(l => l.Url).ToHashSet(StringComparer.Ordinal);
        int added = 0;
        bool barWasEmpty = bar.Children.Count == 0;
        foreach (var imp in imports)
        {
            var ibar = imp.Children?.FirstOrDefault(c => c.Type == "folder" && c.Title is "Barra de marcadores" or "Bookmarks bar" or "Barra de favoritos" or "Favorites bar");
            if (ibar != null && barWasEmpty)
            {
                imp.Children!.Remove(ibar);
                foreach (var c in ibar.Children ?? []) if (KeepNew(c, seen, ref added) is { } n) bar.Children.Add(n);
                barWasEmpty = false;
            }
            int i = otros.Children.IndexOf(imp);
            if (KeepNew(imp, seen, ref added) == null) otros.Children.RemoveAt(i);
        }
        return true;
    }

    static string NewId() => Guid.NewGuid().ToString("N")[..12];

    static BookmarkNode FromChromium(string json, string name)
    {
        using var doc = JsonDocument.Parse(json);
        var folder = new BookmarkNode { Id = NewId(), Type = "folder", Title = "Importados de " + name, Children = [] };
        if (doc.RootElement.TryGetProperty("roots", out var roots))
            foreach (var key in new[] { "bookmark_bar", "other", "synced" })
                if (roots.TryGetProperty(key, out var r) && Convert(r) is { } n && n.Children?.Count > 0)
                {
                    if (key == "bookmark_bar") n.Id = BarTag;
                    folder.Children!.Add(n);
                }
        return folder;

        static BookmarkNode? Convert(JsonElement e)
        {
            var type = e.TryGetProperty("type", out var t) ? t.GetString() : "";
            var title = e.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
            if (type == "url")
                return new BookmarkNode { Id = NewId(), Type = "link", Title = title, Url = e.GetProperty("url").GetString() };
            var node = new BookmarkNode { Id = NewId(), Type = "folder", Title = title, Children = [] };
            if (e.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) if (Convert(c) is { } cn) node.Children.Add(cn);
            return node;
        }
    }

    // ------------------------------------------------------------------ Firefox

    /// <summary>Firefox guarda copias diarias en bookmarkbackups/*.jsonlz4 (JSON comprimido con LZ4).</summary>
    static string? FirefoxBackup()
    {
        var profiles = Path.Combine(Roaming, @"Mozilla\Firefox\Profiles");
        if (!Directory.Exists(profiles)) return null;
        return Directory.GetDirectories(profiles)
            .Select(p => Path.Combine(p, "bookmarkbackups"))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.jsonlz4"))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    static BookmarkNode FromFirefox()
    {
        var file = FirefoxBackup() ?? throw new FileNotFoundException("No hay copia de marcadores de Firefox.");
        var data = File.ReadAllBytes(file);
        // Cabecera "mozLz40\0" + tamaño descomprimido (LE32) + bloque LZ4.
        if (data.Length < 12 || Encoding.ASCII.GetString(data, 0, 7) != "mozLz40") throw new InvalidDataException("Formato de Firefox no reconocido.");
        int size = BitConverter.ToInt32(data, 8);
        var json = Encoding.UTF8.GetString(Lz4Block(data.AsSpan(12), size));
        using var doc = JsonDocument.Parse(json);
        var folder = new BookmarkNode { Id = NewId(), Type = "folder", Title = "Importados de Firefox", Children = [] };
        if (Convert(doc.RootElement) is { Children: { } top })
            foreach (var c in top) if (c.Type == "link" || c.Children?.Count > 0) folder.Children!.Add(c);
        return folder;

        static BookmarkNode? Convert(JsonElement e)
        {
            var type = e.TryGetProperty("type", out var t) ? t.GetString() : "";
            var title = e.TryGetProperty("title", out var tt) ? tt.GetString() ?? "" : "";
            if (type == "text/x-moz-place")
            {
                var uri = e.TryGetProperty("uri", out var u) ? u.GetString() : null;
                return uri != null && uri.StartsWith("http", StringComparison.Ordinal) ? new BookmarkNode { Id = NewId(), Type = "link", Title = title, Url = uri } : null;
            }
            if (type != "text/x-moz-place-container") return null;
            var node = new BookmarkNode { Id = title == "toolbar" ? BarTag : NewId(), Type = "folder", Title = title switch { "toolbar" => "Barra de marcadores", "menu" => "Menú de marcadores", "unfiled" => "Otros marcadores", _ => title }, Children = [] };
            if (e.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) if (Convert(c) is { } cn) node.Children.Add(cn);
            return node;
        }
    }

    /// <summary>Descompresor de bloques LZ4 (formato de bloque, sin marco).</summary>
    static byte[] Lz4Block(ReadOnlySpan<byte> src, int size)
    {
        var dst = new byte[size];
        int si = 0, di = 0;
        while (si < src.Length)
        {
            int token = src[si++];
            int lit = token >> 4;
            if (lit == 15) { int b; do { b = src[si++]; lit += b; } while (b == 255); }
            src.Slice(si, lit).CopyTo(dst.AsSpan(di));
            si += lit; di += lit;
            if (si >= src.Length) break;
            int offset = src[si] | (src[si + 1] << 8);
            si += 2;
            int len = token & 15;
            if (len == 15) { int b; do { b = src[si++]; len += b; } while (b == 255); }
            len += 4;
            for (int k = 0; k < len; k++, di++) dst[di] = dst[di - offset]; // puede solaparse: copia byte a byte
        }
        return dst;
    }

    // ------------------------------------------------------------------ exportar

    public static string ExportHtml()
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Marcadores</H1>\n<DL><p>\n");
        foreach (var c in Store.Bookmarks.Children ?? []) Write(c, 1);
        sb.Append("</DL><p>\n");
        return sb.ToString();

        void Write(BookmarkNode n, int depth)
        {
            var pad = new string(' ', depth * 4);
            if (n.Type == "link")
                sb.Append(pad).Append("<DT><A HREF=\"").Append(WebUtility.HtmlEncode(n.Url)).Append("\">").Append(WebUtility.HtmlEncode(n.Title)).Append("</A>\n");
            else
            {
                sb.Append(pad).Append("<DT><H3").Append(n.Id == "barra" ? " PERSONAL_TOOLBAR_FOLDER=\"true\"" : "").Append('>').Append(WebUtility.HtmlEncode(n.Title)).Append("</H3>\n")
                  .Append(pad).Append("<DL><p>\n");
                foreach (var c in n.Children ?? []) Write(c, depth + 1);
                sb.Append(pad).Append("</DL><p>\n");
            }
        }
    }
}
