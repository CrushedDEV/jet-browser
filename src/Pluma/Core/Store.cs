using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pluma.Core;

public static class Paths
{
    public static readonly string AppDir = AppContext.BaseDirectory;
    // PLUMA_HOME: carpeta de datos alternativa (pruebas sin tocar el perfil normal).
    public static readonly string Root = Environment.GetEnvironmentVariable("PLUMA_HOME") is { Length: > 0 } h ? h
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jet");
    public static readonly string Profile = Path.Combine(Root, "Perfil");
    public static readonly string Adblock = Path.Combine(Root, "adblock");
    public static readonly string Extensions = Path.Combine(Root, "extensiones");
    public static readonly string Assets = Path.Combine(AppDir, "Assets");
    public static string File(string name) => Path.Combine(Root, name);
}

public sealed class Settings
{
    public string Search { get; set; } = "brave";
    public bool Dark { get; set; } = true;
    public HashSet<string> DarkOff { get; set; } = [];
    public HashSet<string> ShieldsOff { get; set; } = [];
    public long TotalBlocked { get; set; }
    public bool RestoreSession { get; set; } = true;
    public DateTime FiltersUpdated { get; set; }
    /// <summary>Extensiones que el usuario ha quitado de la barra (por defecto se fijan).</summary>
    public HashSet<string> ExtUnpinned { get; set; } = [];
    public DateTime ExtUpdated { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public DateTime UpdateChecked { get; set; }

    // Rendimiento
    /// <summary>YouTube solo con códecs que la tarjeta gráfica decodifica (nada de decodificar con la CPU).</summary>
    public bool PerfCodec { get; set; } = true;
    /// <summary>Resultado de la detección: "av1=0;vp9=1;h264=1" (1 = decodificación por hardware).</summary>
    public string PerfHwDecode { get; set; } = "";
    /// <summary>Versión del motor con la que se hizo la detección (se repite si cambia).</summary>
    public string PerfHwDecodeEngine { get; set; } = "";
    /// <summary>Sin vistas previas, luz ambiental ni vídeos que se reproducen solos (YouTube, Twitch).</summary>
    public bool PerfNoAutoplay { get; set; } = true;
    /// <summary>Calidad máxima en YouTube: 0 = automática, o 1080 / 720 / 480.</summary>
    public int PerfYtQuality { get; set; }
    /// <summary>Pide a las webs menos animaciones (prefers-reduced-motion).</summary>
    public bool PerfReduceMotion { get; set; }

    // ---------------------------------------------------------------- apariencia
    public string Theme { get; set; } = "oscuro";
    public string Accent { get; set; } = "#767eff";
    public Dictionary<string, string> CustomTheme { get; set; } = [];
    public bool AdaptiveColor { get; set; }
    public bool Mica { get; set; }
    public string Density { get; set; } = "normal";
    public int Radius { get; set; } = 8;
    public string UiFont { get; set; } = "";
    public string TabLayout { get; set; } = "arriba";
    public bool VerticalCollapsed { get; set; }
    public bool Compact { get; set; }
    public string BookmarksBar { get; set; } = "nueva";
    public List<string> Toolbar { get; set; } = ["atras", "adelante", "recargar", "extensiones", "oscuro"];
    public int TabMaxWidth { get; set; } = 236;
    public string HomeUrl { get; set; } = "";

    // ---------------------------------------------------------------- pestaña nueva
    public string NtpBackground { get; set; } = "degradado";
    public string NtpColor { get; set; } = "#1c1d24";
    public string NtpImage { get; set; } = "";
    public bool NtpClock { get; set; } = true;
    public bool NtpStats { get; set; } = true;
    public bool NtpSearch { get; set; } = true;
    public bool NtpSites { get; set; } = true;
    public string NtpSitesMode { get; set; } = "frecuentes";
    public List<SpeedDial> SpeedDial { get; set; } = [];

    // ---------------------------------------------------------------- pestañas
    public bool TreeTabs { get; set; } = true;
    public bool HoverPreview { get; set; } = true;
    public int AutoCloseDays { get; set; }
    public int SleepMinutes { get; set; } = 5;
    public int DiscardMinutes { get; set; } = 30;
    public HashSet<string> NeverSleep { get; set; } = [];
    public string NewTabPosition { get; set; } = "final";

    // ---------------------------------------------------------------- control
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public bool Gestures { get; set; } = true;
    public Dictionary<string, string> GestureMap { get; set; } = new()
    {
        ["L"] = "atras", ["R"] = "adelante", ["D"] = "nuevaPestana", ["DR"] = "cerrarPestana",
        ["UD"] = "recargar", ["DU"] = "reabrir", ["U"] = "arriba",
    };
    public string GlanceModifier { get; set; } = "alt";

    // ---------------------------------------------------------------- panel lateral
    public List<WebPanel> Panels { get; set; } = [];
    public string PanelSide { get; set; } = "derecha";
    public int PanelWidth { get; set; } = 380;

    // ---------------------------------------------------------------- privacidad
    public ClearOnExit ClearOnExit { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> SitePerms { get; set; } = [];
    public Dictionary<string, string> UserStyles { get; set; } = [];
    public string Doh { get; set; } = "off";
    public string DohCustom { get; set; } = "";
    public int RamLimitMb { get; set; }

    // ---------------------------------------------------------------- otros
    public string SyncFolder { get; set; } = "";
    public string ReaderFont { get; set; } = "serif";
    public int ReaderSize { get; set; } = 19;
    public int ReaderWidth { get; set; } = 680;

    /// <summary>Ya se ha visto la bienvenida (configuración inicial).</summary>
    public bool WelcomeDone { get; set; }
    /// <summary>Ya se arreglaron las importaciones de marcadores de la versión anterior.</summary>
    public bool ImportRepaired { get; set; }
}

public sealed class SpeedDial
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class WebPanel
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public bool Mobile { get; set; }
}

public sealed class ClearOnExit
{
    public bool Cookies { get; set; }
    public bool History { get; set; }
    public bool Cache { get; set; }
    public bool Downloads { get; set; }
}

public sealed class HistoryEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public int Visits { get; set; }
    public long Last { get; set; }
}

public sealed class SessionTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public int Id { get; set; }
    public bool Pinned { get; set; }
    public int Group { get; set; }
    public string Space { get; set; } = "";
    public int Opener { get; set; }
    public long LastActive { get; set; }
    public int Split { get; set; }
}

public sealed class TabGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Color { get; set; }
    public bool Collapsed { get; set; }
}

public sealed class Space
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    /// <summary>Perfil del motor ("" = el normal). Otro nombre = cookies y sesiones aparte.</summary>
    public string Profile { get; set; } = "";
    public int Color { get; set; }
}

public sealed class Session
{
    public List<SessionTab> Tabs { get; set; } = [];
    public int Active { get; set; }
    public List<TabGroup> Groups { get; set; } = [];
    public List<Space> Spaces { get; set; } = [];
    public string ActiveSpace { get; set; } = "";
    /// <summary>Posición y tamaño de la ventana (x, y, ancho, alto) y si estaba maximizada.</summary>
    public int[]? Window { get; set; }
    public bool Maximized { get; set; }
    /// <summary>El resto de ventanas abiertas (la primera es esta misma sesión).</summary>
    public List<Session> Others { get; set; } = [];
    /// <summary>Pantallas divididas: por cada una, la proporción de cada panel.</summary>
    public Dictionary<int, float[]> SplitRatios { get; set; } = [];
}

/// <summary>Marcador o carpeta (árbol).</summary>
public sealed class BookmarkNode
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "link"; // "link" | "folder"
    public string Title { get; set; } = "";
    public string? Url { get; set; }
    public List<BookmarkNode>? Children { get; set; }
}

public sealed class Note
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public long Updated { get; set; }
}

public sealed class ClosedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public long Closed { get; set; }
}

public sealed class DownloadItem
{
    public string Url { get; set; } = "";
    public string Path { get; set; } = "";
    public long Total { get; set; }
    public string State { get; set; } = ""; // "ok" | "error" | "cancelado"
    public long When { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = false, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(List<HistoryEntry>))]
[JsonSerializable(typeof(Session))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(BookmarkNode))]
[JsonSerializable(typeof(List<BookmarkNode>))]
[JsonSerializable(typeof(List<Note>))]
[JsonSerializable(typeof(List<ClosedTab>))]
[JsonSerializable(typeof(List<DownloadItem>))]
internal partial class StoreJson : JsonSerializerContext;

/// <summary>Persistencia mínima en JSON (ajustes, historial, sesión). Escrituras diferidas.</summary>
public static class Store
{
    public static Settings Settings { get; private set; } = new();
    static List<HistoryEntry> _history = [];
    static Dictionary<string, HistoryEntry> _historyIndex = new(StringComparer.Ordinal);
    static System.Threading.Timer? _saveTimer;
    static bool _dirtySettings, _dirtyHistory;
    static readonly object _lock = new();

    public static void Load()
    {
        Directory.CreateDirectory(Paths.Root);
        Settings = Read(Paths.File("ajustes.json"), StoreJson.Default.Settings) ?? new Settings();
        Normalize(Settings);
    }

    static void Normalize(Settings s)
    {
        s.DarkOff = new HashSet<string>(s.DarkOff, StringComparer.OrdinalIgnoreCase);
        s.ShieldsOff = new HashSet<string>(s.ShieldsOff, StringComparer.OrdinalIgnoreCase);
        s.NeverSleep = new HashSet<string>(s.NeverSleep, StringComparer.OrdinalIgnoreCase);
        s.ExtUnpinned = new HashSet<string>(s.ExtUnpinned, StringComparer.Ordinal);
        s.Radius = Math.Clamp(s.Radius, 0, 16);
        s.TabMaxWidth = Math.Clamp(s.TabMaxWidth, 120, 320);
        s.PanelWidth = Math.Clamp(s.PanelWidth, 260, 720);
        // Direcciones internas de cuando el navegador se llamaba Pluma.
        s.NtpImage = s.NtpImage.Replace("https://pluma.data/", "https://jet.data/");
        foreach (var p in s.Panels) p.Url = p.Url.Replace("https://pluma.local/", "https://jet.local/");
        if (s.ReaderFont is not ("serif" or "sans")) s.ReaderFont = "serif";
        s.ReaderSize = Math.Clamp(s.ReaderSize, 14, 26);
        s.ReaderWidth = Math.Clamp(s.ReaderWidth, 560, 900);
    }

    // ------------------------------------------------------------------ ajustes como JSON (páginas internas)

    public static string SettingsJson() => JsonSerializer.Serialize(Settings, StoreJson.Default.Settings);

    /// <summary>Aplica un parche parcial (claves camelCase) sobre los ajustes actuales.</summary>
    public static void PatchSettings(System.Text.Json.Nodes.JsonObject patch)
    {
        var cur = System.Text.Json.Nodes.JsonNode.Parse(SettingsJson())!.AsObject();
        foreach (var (k, v) in patch)
        {
            if (k is "totalBlocked" or "filtersUpdated" or "extUpdated" or "updateChecked" or "perfHwDecode" or "perfHwDecodeEngine") continue;
            cur[k] = v?.DeepClone();
        }
        var next = cur.Deserialize(StoreJson.Default.Settings);
        if (next == null) return;
        Normalize(next);
        Settings = next;
        SaveSettingsSoon();
    }

    // ------------------------------------------------------------------ marcadores, notas, cerradas, descargas

    static BookmarkNode? _bookmarks;
    public static BookmarkNode Bookmarks
    {
        get
        {
            if (_bookmarks != null) return _bookmarks;
            _bookmarks = Read(Paths.File("marcadores.json"), StoreJson.Default.BookmarkNode) ?? new BookmarkNode { Id = "root", Type = "folder", Title = "Marcadores", Children = [] };
            _bookmarks.Children ??= [];
            if (!_bookmarks.Children.Any(c => c.Id == "barra"))
                _bookmarks.Children.Insert(0, new BookmarkNode { Id = "barra", Type = "folder", Title = "Barra de marcadores", Children = [] });
            if (!_bookmarks.Children.Any(c => c.Id == "otros"))
                _bookmarks.Children.Add(new BookmarkNode { Id = "otros", Type = "folder", Title = "Otros marcadores", Children = [] });
            if (!Settings.ImportRepaired)
            {
                Settings.ImportRepaired = true;
                SaveSettingsSoon();
                if (Import.RepairOldImports(_bookmarks)) SaveBookmarks();
            }
            return _bookmarks;
        }
    }
    public static BookmarkNode BookmarkBar => Bookmarks.Children!.First(c => c.Id == "barra");
    public static void SetBookmarks(BookmarkNode root)
    {
        // Una página interna con datos viejos o a medias no puede dejar los marcadores sin sus carpetas base.
        root.Children ??= [];
        if (!root.Children.Any(c => c.Id == "barra")) root.Children.Insert(0, new BookmarkNode { Id = "barra", Type = "folder", Title = "Barra de marcadores", Children = [] });
        if (!root.Children.Any(c => c.Id == "otros")) root.Children.Add(new BookmarkNode { Id = "otros", Type = "folder", Title = "Otros marcadores", Children = [] });
        foreach (var c in root.Children) if (c.Type == "folder") c.Children ??= [];
        _bookmarks = root;
        SaveBookmarks();
    }
    public static void SaveBookmarks()
    {
        _bookmarkUrls = null;
        if (_bookmarks != null) WriteSoon(Paths.File("marcadores.json"), _bookmarks, StoreJson.Default.BookmarkNode);
    }

    static HashSet<string>? _bookmarkUrls;
    /// <summary>¿Está guardada esta dirección? (se consulta en cada repintado de la barra: va por índice).</summary>
    public static bool IsBookmarked(string url) =>
        (_bookmarkUrls ??= new HashSet<string>(AllLinks().Select(l => l.Url ?? ""), StringComparer.Ordinal)).Contains(url);

    public static IEnumerable<BookmarkNode> AllLinks(BookmarkNode? n = null)
    {
        n ??= Bookmarks;
        if (n.Type == "link") { yield return n; yield break; }
        foreach (var c in n.Children ?? []) foreach (var l in AllLinks(c)) yield return l;
    }
    public static BookmarkNode? FindBookmark(string url) => AllLinks().FirstOrDefault(l => l.Url == url);

    static List<Note>? _notes;
    public static List<Note> Notes => _notes ??= Read(Paths.File("notas.json"), StoreJson.Default.ListNote) ?? [];
    public static void SaveNotes(List<Note> notes) { _notes = notes; WriteSoon(Paths.File("notas.json"), notes, StoreJson.Default.ListNote); }

    static List<ClosedTab>? _closed;
    public static List<ClosedTab> Closed => _closed ??= Read(Paths.File("cerradas.json"), StoreJson.Default.ListClosedTab) ?? [];
    public static void AddClosed(string url, string title)
    {
        if (!url.StartsWith("http", StringComparison.Ordinal)) return;
        Closed.Insert(0, new ClosedTab { Url = url, Title = title, Closed = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        if (Closed.Count > 100) Closed.RemoveRange(100, Closed.Count - 100);
        SaveClosed();
    }
    public static void SaveClosed() => WriteSoon(Paths.File("cerradas.json"), Closed, StoreJson.Default.ListClosedTab);

    static List<DownloadItem>? _downloads;
    public static List<DownloadItem> Downloads => _downloads ??= Read(Paths.File("descargas.json"), StoreJson.Default.ListDownloadItem) ?? [];
    public static void SaveDownloads()
    {
        if (_downloads == null) return;
        if (_downloads.Count > 200) _downloads.RemoveRange(200, _downloads.Count - 200);
        WriteSoon(Paths.File("descargas.json"), _downloads, StoreJson.Default.ListDownloadItem);
    }

    // ------------------------------------------------------------------ historial (consultas de la página)

    public static List<HistoryEntry> QueryHistory(string q, long before, int limit)
    {
        lock (_lock)
        {
            EnsureHistory();
            IEnumerable<HistoryEntry> e = _history;
            if (before > 0) e = e.Where(h => h.Last < before);
            if (!string.IsNullOrWhiteSpace(q))
                e = e.Where(h => h.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || h.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
            return e.OrderByDescending(h => h.Last).Take(Math.Clamp(limit, 1, 500)).ToList();
        }
    }

    public static void DeleteHistory(IEnumerable<string> urls)
    {
        lock (_lock)
        {
            EnsureHistory();
            foreach (var u in urls)
                if (_historyIndex.Remove(u, out var e)) _history.Remove(e);
            _dirtyHistory = true;
        }
        Schedule();
    }

    public static void ClearHistorySince(long sinceUnix)
    {
        lock (_lock)
        {
            EnsureHistory();
            foreach (var e in _history.Where(h => h.Last >= sinceUnix).ToList()) { _history.Remove(e); _historyIndex.Remove(e.Url); }
            _dirtyHistory = true;
        }
        Schedule();
    }

    static bool _historyLoaded;
    static void EnsureHistory()
    {
        // Una sola vez: si se volviera a leer con la lista vacía, un historial recién borrado reaparecería.
        if (_historyLoaded) return;
        _historyLoaded = true;
        _history = Read(Paths.File("historial.json"), StoreJson.Default.ListHistoryEntry) ?? [];
        foreach (var h in _history) _historyIndex[h.Url] = h;
    }

    static T? Read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        if (!System.IO.File.Exists(path)) return default;
        try { return JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(path), info); }
        catch (Exception ex)
        {
            // Archivo dañado (apagón, disco lleno…): se aparta para poder rescatarlo y se usa la copia anterior.
            Program.LogError(ex);
            try { System.IO.File.Copy(path, path + ".dañado", true); } catch { }
            try { if (System.IO.File.Exists(path + ".bak")) return JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(path + ".bak"), info); } catch { }
            return default;
        }
    }

    static readonly object _ioLock = new();
    static readonly Dictionary<string, byte[]> _pending = [];
    static Task _writer = Task.CompletedTask;

    /// <summary>
    /// Guarda en segundo plano (cerrar una pestaña o añadir un marcador nunca espera al disco). La copia
    /// se hace ahora; si llegan varias del mismo archivo, solo se escribe la última. Flush() espera a que acabe.
    /// </summary>
    static void WriteSoon<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        WriteSoon(path, JsonSerializer.SerializeToUtf8Bytes(value, info));

    static void WriteSoon(string path, byte[] bytes)
    {
        lock (_pending)
        {
            _pending[path] = bytes;
            if (_pending.Count == 1) _writer = _writer.ContinueWith(_ => Drain(), TaskScheduler.Default);
        }
    }

    static void Drain()
    {
        for (int fails = 0; fails < 5;)
        {
            string path; byte[] bytes;
            lock (_pending)
            {
                if (_pending.Count == 0) return;
                (path, bytes) = _pending.First();
            }
            bool ok = WriteBytes(path, bytes);
            lock (_pending)
                if (ok && _pending.TryGetValue(path, out var now) && ReferenceEquals(now, bytes)) _pending.Remove(path); // si entretanto llegó otra versión, se escribe
            if (!ok) { fails++; Thread.Sleep(200 * fails); }
        }
        lock (_pending) _pending.Clear(); // disco lleno o sin permiso: no insistir para siempre
    }

    static bool Write<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        try { return WriteBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, info)); }
        catch (Exception ex) { Program.Trace("guardar " + Path.GetFileName(path) + ": " + ex.Message); return false; } // cambió mientras se copiaba
    }

    /// <summary>Escritura atómica: o queda el archivo nuevo entero o el anterior, nunca uno a medias. False si no se pudo.</summary>
    static bool WriteBytes(string path, byte[] bytes)
    {
        try
        {
            lock (_ioLock)
            {
                var tmp = path + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes);
                    fs.Flush(true);
                }
                if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, path + ".bak", true);
                else System.IO.File.Move(tmp, path);
            }
            return true;
        }
        catch (Exception ex) { Program.Trace("guardar " + Path.GetFileName(path) + ": " + ex.Message); return false; }
    }

    public static void SaveSettingsSoon() { lock (_lock) _dirtySettings = true; Schedule(); }

    static void Schedule()
    {
        _saveTimer ??= new System.Threading.Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        _saveTimer.Change(1500, Timeout.Infinite);
    }

    public static void Flush()
    {
        bool s, h;
        List<HistoryEntry>? snapshot = null;
        lock (_lock)
        {
            s = _dirtySettings; h = _dirtyHistory;
            _dirtySettings = _dirtyHistory = false;
            if (h) snapshot = [.. _history];
        }
        // Si algo cambia los datos justo mientras se escriben, no se pierde: se reintenta en un momento.
        bool retry = false;
        if (s && !Write(Paths.File("ajustes.json"), Settings, StoreJson.Default.Settings)) { lock (_lock) _dirtySettings = true; retry = true; }
        if (h && snapshot != null && !Write(Paths.File("historial.json"), snapshot, StoreJson.Default.ListHistoryEntry)) { lock (_lock) _dirtyHistory = true; retry = true; }
        if (retry && ++_retries < 5) Schedule(); else if (!retry) _retries = 0;
    }

    /// <summary>Al salir: escribe lo que falte y espera a que termine.</summary>
    public static void FlushAll()
    {
        Flush();
        Task w;
        lock (_pending) w = _writer;
        try { w.Wait(5000); } catch { }
    }
    static int _retries;

    // ------------------------------------------------------------------ historial

    public static void AddVisit(string url, string title)
    {
        if (!url.StartsWith("http", StringComparison.Ordinal)) return;
        lock (_lock)
        {
            EnsureHistory();
            if (!_historyIndex.TryGetValue(url, out var e))
            {
                e = new HistoryEntry { Url = url };
                _historyIndex[url] = e;
                _history.Add(e);
                if (_history.Count > 4000)
                {
                    _history.Sort((a, b) => b.Last.CompareTo(a.Last));
                    foreach (var old in _history.Skip(3000)) _historyIndex.Remove(old.Url);
                    _history.RemoveRange(3000, _history.Count - 3000);
                }
            }
            e.Visits++;
            e.Last = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!string.IsNullOrEmpty(title)) e.Title = title;
            _dirtyHistory = true;
        }
        Schedule();
    }

    public static void UpdateTitle(string url, string title)
    {
        lock (_lock)
        {
            EnsureHistory();
            if (!_historyIndex.TryGetValue(url, out var e) || e.Title == title) return;
            e.Title = title;
            _dirtyHistory = true;
        }
        Schedule();
    }

    /// <summary>Autocompletado en línea: primera URL del historial cuyo host empiece por lo tecleado.</summary>
    public static string? Complete(string typed)
    {
        if (typed.Length < 2 || typed.Contains(' ')) return null;
        lock (_lock)
        {
            EnsureHistory();
            HistoryEntry? best = null;
            foreach (var e in _history)
            {
                var bare = Bare(e.Url);
                if (bare.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && (best == null || e.Visits > best.Visits))
                    best = e;
            }
            if (best == null) return null;
            // Completa solo hasta el final del host si lo tecleado aún no lo cubre.
            var b = Bare(best.Url);
            int slash = b.IndexOf('/');
            if (slash > 0 && typed.Length <= slash) return b[..slash];
            return b.TrimEnd('/');
        }
    }

    public static string Bare(string url)
    {
        var s = url;
        if (s.StartsWith("https://", StringComparison.Ordinal)) s = s[8..];
        else if (s.StartsWith("http://", StringComparison.Ordinal)) s = s[7..];
        if (s.StartsWith("www.", StringComparison.Ordinal)) s = s[4..];
        return s;
    }

    public static List<HistoryEntry> TopSites(int n)
    {
        lock (_lock)
        {
            EnsureHistory();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return _history
                .Select(e => (e, host: Uri.TryCreate(e.Url, UriKind.Absolute, out var u) ? u.Host : ""))
                .Where(x => x.host.Length > 0)
                .GroupBy(x => x.host, x => x.e)
                .Select(g => (g.OrderByDescending(x => x.Visits).First(), score: g.Sum(x => x.Visits) / (1.0 + (now - g.Max(x => x.Last)) / 604800.0)))
                .OrderByDescending(t => t.score)
                .Take(n)
                .Select(t => t.Item1)
                .ToList();
        }
    }

    public static void ClearHistory()
    {
        lock (_lock) { _historyLoaded = true; _history.Clear(); _historyIndex.Clear(); _dirtyHistory = true; }
        Schedule();
    }

    // ------------------------------------------------------------------ sesión

    public static Session? LoadSession() => Read(Paths.File("sesion.json"), StoreJson.Default.Session);
    static byte[] _lastSession = [];
    /// <summary>Guarda la sesión solo si ha cambiado algo desde la última vez.</summary>
    public static void SaveSession(Session s)
    {
        var now = JsonSerializer.SerializeToUtf8Bytes(s, StoreJson.Default.Session);
        if (now.AsSpan().SequenceEqual(_lastSession)) return;
        _lastSession = now;
        WriteSoon(Paths.File("sesion.json"), now);
    }

    // ------------------------------------------------------------------ sugerencias de la barra de direcciones

    /// <summary>Historial que encaja con todas las palabras escritas, lo más visitado y reciente primero.</summary>
    public static List<HistoryEntry> Suggest(string typed, int max)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        lock (_lock)
        {
            EnsureHistory();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var found = new List<(HistoryEntry e, double score)>();
            foreach (var e in _history)
            {
                bool all = true;
                foreach (var w in words)
                    if (!e.Url.Contains(w, StringComparison.OrdinalIgnoreCase) && !e.Title.Contains(w, StringComparison.OrdinalIgnoreCase)) { all = false; break; }
                if (!all) continue;
                double score = (1 + Math.Log(1 + e.Visits)) / (1 + (now - e.Last) / 1209600.0); // pierde la mitad en 2 semanas
                if (Bare(e.Url).StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) score *= 4;
                found.Add((e, score));
            }
            return found.OrderByDescending(f => f.score).Take(max).Select(f => f.e).ToList();
        }
    }
}
