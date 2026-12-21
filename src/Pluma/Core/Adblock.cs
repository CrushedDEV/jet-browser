using System.Diagnostics;
using System.Net;
using System.Text;

namespace Pluma.Core;

/// <summary>
/// Escudos: el motor de Brave (adblock-rust) con las mismas listas que Brave activa
/// por defecto (uBlock Origin, EasyList, EasyPrivacy, listas propias de Brave,
/// avisos de cookies) más las regionales en español. Se compila una vez y se guarda
/// en binario para que arrancar cueste milisegundos.
/// </summary>
public static class Adblock
{
    const string UBO = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/";
    const string BRAVE = "https://raw.githubusercontent.com/brave/adblock-lists/master/";
    public const string ResourcesUrl = "https://raw.githubusercontent.com/brave/adblock-resources/master/dist/resources.json";

    /// <summary>(url, permiso). Permiso 1 = lista de confianza (puede usar scriptlets trusted-*), igual que en Brave.</summary>
    public static readonly (string url, byte perm)[] Lists =
    [
        // Brave Default Adblock Filters
        (UBO + "filters.txt", 1), (UBO + "filters-2020.txt", 1), (UBO + "filters-2021.txt", 1),
        (UBO + "filters-2022.txt", 1), (UBO + "filters-2023.txt", 1), (UBO + "filters-2024.txt", 1),
        (UBO + "filters-2025.txt", 1), (UBO + "filters-2026.txt", 1), (UBO + "filters-general.txt", 1),
        (UBO + "badware.txt", 1), (UBO + "resource-abuse.txt", 1), (UBO + "unbreak.txt", 1),
        (UBO + "quick-fixes.txt", 1), (UBO + "ubo-link-shorteners.txt", 1),
        ("https://easylist.to/easylist/easylist.txt", 1),
        ("https://malware-filter.gitlab.io/malware-filter/urlhaus-filter-agh-online.txt", 1),
        (BRAVE + "brave-unbreak.txt", 1), (BRAVE + "brave-lists/brave-specific.txt", 1),
        (BRAVE + "brave-lists/brave-social.txt", 1), (BRAVE + "brave-lists/brave-unbreak.txt", 1),
        (BRAVE + "brave-lists/brave-sugarcoat.txt", 1),
        // Brave Default Privacy Filters
        ("https://easylist.to/easylist/easyprivacy.txt", 1), (UBO + "privacy.txt", 1),
        // Brave First Party Filters
        (BRAVE + "brave-lists/brave-firstparty.txt", 1), (BRAVE + "brave-lists/brave-firstparty-regional.txt", 1),
        // Avisos de cookies + promos de apps (activadas por defecto en Brave)
        ("https://secure.fanboy.co.nz/fanboy-cookiemonster_ubo.txt", 1), (UBO + "annoyances-cookies.txt", 1),
        (BRAVE + "brave-lists/brave-cookie-specific.txt", 1),
        (BRAVE + "brave-lists/brave-elc-resources.txt", 1),
        (BRAVE + "brave-lists/brave-cookie-notice-blocker-exceptions.txt", 1),
        ("https://secure.fanboy.co.nz/fanboy-mobile-notifications.txt", 1),
        // Regionales: España / Latinoamérica
        ("https://easylist-downloads.adblockplus.org/easylistspanish.txt", 0),
        ("https://filters.adtidy.org/extension/ublock/filters/9.txt", 0),
    ];

    static nint _engine;
    static readonly Dictionary<string, Cosmetic> _cosmeticCache = new(StringComparer.Ordinal);
    static readonly LinkedList<string> _cosmeticOrder = new();
    public static Task Ready { get; private set; } = Task.CompletedTask;
    public static bool IsReady => _engine != 0;
    public static event Action? EngineChanged;

    static string DatPath => Path.Combine(Paths.Adblock, "motor.dat");
    static string ResPath => Path.Combine(Paths.Adblock, "resources.json");

    public static void Start()
    {
        Ready = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            // 1) caché del usuario (actualizada)  2) la que viene con el navegador
            var dat = File.Exists(DatPath) ? DatPath : Path.Combine(Paths.AppDir, "filtros", "motor.dat");
            var res = File.Exists(ResPath) ? ResPath : Path.Combine(Paths.AppDir, "filtros", "resources.json");
            if (File.Exists(dat))
            {
                var e = AdblockNative.Deserialize(File.ReadAllBytes(dat));
                if (e == 0 && dat == DatPath) // la copia actualizada está dañada: vale la que viene con Jet
                {
                    try { File.Delete(DatPath); } catch { }
                    var own = Path.Combine(Paths.AppDir, "filtros", "motor.dat");
                    if (File.Exists(own)) e = AdblockNative.Deserialize(File.ReadAllBytes(own));
                }
                if (e != 0 && File.Exists(res)) AdblockNative.UseResources(e, File.ReadAllBytes(res));
                if (e != 0) Swap(e);
            }
            if (File.Exists(RulesPath)) LoadUserRules();
            Debug.WriteLine($"[adblock] cargado en {sw.ElapsedMilliseconds} ms");
        });
        // Actualiza en segundo plano cada 3 días (o si nunca se ha hecho).
        Ready.ContinueWith(_ =>
        {
            if (!IsReady || (DateTime.UtcNow - Store.Settings.FiltersUpdated).TotalDays > 3)
                _ = Task.Run(async () =>
                {
                    await Task.Delay(IsReady ? 20000 : 0); // no compite con el arranque
                    try
                    {
                        await UpdateAsync(Paths.Adblock);
                        Store.Settings.FiltersUpdated = DateTime.UtcNow;
                        Store.SaveSettingsSoon();
                    }
                    catch (Exception ex) { Debug.WriteLine("[adblock] update: " + ex.Message); }
                });
        });
    }

    static void Swap(nint e)
    {
        var old = Interlocked.Exchange(ref _engine, e);
        lock (_cosmeticCache) { _cosmeticCache.Clear(); _cosmeticOrder.Clear(); }
        if (old != 0)
        {
            // Libera el motor anterior cuando ya nadie puede estar usándolo.
            _ = Task.Delay(30000).ContinueWith(_ => AdblockNative.ab_engine_free(old));
        }
        EngineChanged?.Invoke();
    }

    // ------------------------------------------------------------------ actualización

    /// <summary>Descarga las listas, compila el motor y lo guarda en <paramref name="outDir"/>.</summary>
    public static async Task UpdateAsync(string outDir, Action<string>? log = null)
    {
        Directory.CreateDirectory(outDir);
        using var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        })
        { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Jet/1.0");

        var sw = Stopwatch.StartNew();
        var texts = await Task.WhenAll(Lists.Select(async l =>
        {
            try
            {
                var t = await http.GetStringAsync(l.url);
                t = await PreprocessAsync(http, l.url, t, 0);
                log?.Invoke($"  ok  {t.Length / 1024,6} KB  {l.url}");
                return (l.url, l.perm, text: t);
            }
            catch (Exception ex)
            {
                log?.Invoke($"  ERR {l.url}: {ex.Message}");
                return (l.url, l.perm, text: (string?)null);
            }
        }));
        var resources = MergeResources(await http.GetByteArrayAsync(ResourcesUrl));
        log?.Invoke($"descarga: {sw.ElapsedMilliseconds} ms");

        int ok = texts.Count(t => t.text != null);
        if (ok < Lists.Length / 2) throw new Exception($"solo se descargaron {ok}/{Lists.Length} listas");

        sw.Restart();
        var set = AdblockNative.ab_set_new();
        foreach (var t in texts)
            if (t.text != null) AdblockNative.AddList(set, t.text, t.perm);
        var engine = AdblockNative.ab_set_build(set);
        if (engine == 0) throw new Exception("no se pudo compilar el motor");
        var dat = AdblockNative.Serialize(engine);
        log?.Invoke($"compilado: {sw.ElapsedMilliseconds} ms, {dat.Length / 1024} KB");

        // Primero a un archivo aparte: si el equipo se apaga a medias, los filtros de antes siguen enteros.
        foreach (var (name, bytes) in new[] { ("motor.dat", dat), ("resources.json", resources) })
        {
            var path = Path.Combine(outDir, name);
            File.WriteAllBytes(path + ".nuevo", bytes);
            File.Move(path + ".nuevo", path, true);
        }

        if (outDir == Paths.Adblock)
        {
            AdblockNative.UseResources(engine, resources);
            Swap(engine);
        }
        else AdblockNative.ab_engine_free(engine);
    }

    /// <summary>
    /// Une los recursos de Brave (descargados) con los scriptlets y redirecciones de uBlock Origin
    /// que viajan con el navegador (ensamblados por tools/build-resources.mjs, como hace Brave).
    /// </summary>
    static byte[] MergeResources(byte[] brave)
    {
        var uboPath = Path.Combine(Paths.AppDir, "filtros", "recursos-ubo.json");
        if (!File.Exists(uboPath)) return brave;
        var merged = new Dictionary<string, System.Text.Json.Nodes.JsonNode>(StringComparer.Ordinal);
        foreach (var src in new[] { File.ReadAllBytes(uboPath), brave })
            if (System.Text.Json.Nodes.JsonNode.Parse(src) is System.Text.Json.Nodes.JsonArray arr)
                foreach (var n in arr)
                    if (n?["name"]?.GetValue<string>() is { } name) merged[name] = n.DeepClone();
        var all = new System.Text.Json.Nodes.JsonArray([.. merged.Values]);
        return System.Text.Encoding.UTF8.GetBytes(all.ToJsonString());
    }

    /// <summary>Resuelve directivas <c>!#if</c>/<c>!#else</c>/<c>!#endif</c> y <c>!#include</c> como uBO en Chromium.</summary>
    static async Task<string> PreprocessAsync(HttpClient http, string baseUrl, string text, int depth)
    {
        if (!text.Contains("!#", StringComparison.Ordinal)) return text;
        var sb = new StringBuilder(text.Length);
        var stack = new Stack<(bool parentActive, bool cond)>();
        bool active = true;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("!#if ", StringComparison.Ordinal))
            {
                bool c = Eval(line[5..].Trim());
                stack.Push((active, c));
                active = active && c;
                continue;
            }
            if (line.StartsWith("!#else", StringComparison.Ordinal))
            {
                if (stack.Count > 0) { var (pa, c) = stack.Peek(); active = pa && !c; }
                continue;
            }
            if (line.StartsWith("!#endif", StringComparison.Ordinal))
            {
                if (stack.Count > 0) active = stack.Pop().parentActive;
                continue;
            }
            if (!active) continue;
            if (line.StartsWith("!#include ", StringComparison.Ordinal) && depth < 2)
            {
                try
                {
                    var u = new Uri(new Uri(baseUrl), line[10..].Trim()).ToString();
                    var inc = await http.GetStringAsync(u);
                    sb.Append(await PreprocessAsync(http, u, inc, depth + 1)).Append('\n');
                }
                catch { }
                continue;
            }
            sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    // Evaluador de expresiones de preprocesado: !, &&, ||, paréntesis.
    static bool Eval(string expr)
    {
        int i = 0;
        return Or(expr, ref i);

        static bool Or(string s, ref int i)
        {
            bool v = And(s, ref i);
            while (Skip(s, ref i, "||")) v = And(s, ref i) | v;
            return v;
        }
        static bool And(string s, ref int i)
        {
            bool v = Unary(s, ref i);
            while (Skip(s, ref i, "&&")) v = Unary(s, ref i) & v;
            return v;
        }
        static bool Unary(string s, ref int i)
        {
            Ws(s, ref i);
            if (i < s.Length && s[i] == '!') { i++; return !Unary(s, ref i); }
            if (i < s.Length && s[i] == '(')
            {
                i++;
                bool v = Or(s, ref i);
                Skip(s, ref i, ")");
                return v;
            }
            int st = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
            return Token(s[st..i]);
        }
        static bool Skip(string s, ref int i, string tok)
        {
            Ws(s, ref i);
            if (string.CompareOrdinal(s, i, tok, 0, tok.Length) == 0) { i += tok.Length; return true; }
            return false;
        }
        static void Ws(string s, ref int i) { while (i < s.Length && s[i] == ' ') i++; }
        static bool Token(string t) => t switch
        {
            "env_chromium" or "ext_ublock" or "cap_user_stylesheet" or "true" => true,
            _ => false, // env_firefox, env_safari, env_mobile, env_mv3, adguard*, ext_abp, cap_html_filtering...
        };
    }

    // ------------------------------------------------------------------ consultas

    public static uint Check(string url, string source, string type, out string? redirect)
    {
        redirect = null;
        var e = _engine;
        if (e == 0) return 0;
        var flags = AdblockNative.Check(e, url, source, type, out redirect);
        var u = _user;
        if (u != 0)
        {
            var uf = AdblockNative.Check(u, url, source, type, out var ur);
            if ((uf & AdblockNative.Block) != 0) { flags |= AdblockNative.Block; redirect ??= ur; }
            else if ((uf & 4) != 0) { flags &= ~AdblockNative.Block; redirect = null; } // @@excepción propia
        }
        return flags;
    }

    // ------------------------------------------------------------------ reglas propias (y del selector de elementos)

    static nint _user;
    public static string RulesPath => Paths.File("reglas.txt");

    /// <summary>Compila las reglas del usuario en un motor aparte (milisegundos: son pocas).</summary>
    public static int LoadUserRules()
    {
        var text = File.Exists(RulesPath) ? File.ReadAllText(RulesPath) : "";
        int count = text.Split('\n').Count(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('!'));
        nint engine = 0;
        if (count > 0)
        {
            var set = AdblockNative.ab_set_new();
            AdblockNative.AddList(set, text, 1);
            engine = AdblockNative.ab_set_build(set);
        }
        var old = Interlocked.Exchange(ref _user, engine);
        lock (_cosmeticCache) { _cosmeticCache.Clear(); _cosmeticOrder.Clear(); }
        if (old != 0) _ = Task.Delay(30000).ContinueWith(_ => AdblockNative.ab_engine_free(old));
        EngineChanged?.Invoke();
        return count;
    }

    public static void AddUserRule(string rule)
    {
        rule = rule.ReplaceLineEndings(" "); // una regla, una línea
        var text = File.Exists(RulesPath) ? File.ReadAllText(RulesPath) : "! Reglas propias de Jet (sintaxis de uBlock Origin)\n";
        if (!text.EndsWith('\n')) text += "\n";
        File.WriteAllText(RulesPath, text + rule + "\n");
        LoadUserRules();
    }

    static string MergeCosmetic(string main, string user)
    {
        try
        {
            var a = System.Text.Json.Nodes.JsonNode.Parse(main)!.AsObject();
            var b = System.Text.Json.Nodes.JsonNode.Parse(user)!.AsObject();
            foreach (var key in new[] { "hide", "procedural" })
                if (b[key] is System.Text.Json.Nodes.JsonArray add && a[key] is System.Text.Json.Nodes.JsonArray dst)
                    foreach (var x in add) dst.Add(x?.DeepClone());
            if (b["script"]?.GetValue<string>() is { Length: > 0 } s) a["script"] = (a["script"]?.GetValue<string>() ?? "") + "\n" + s;
            return a.ToJsonString();
        }
        catch { return main; }
    }

    public sealed record Cosmetic(string Json, bool GenericHide, string ExceptionsJson);

    /// <summary>Recursos cosméticos por host (JSON tal cual sale del motor), con caché LRU.</summary>
    public static Cosmetic? CosmeticFor(string url)
    {
        var e = _engine;
        if (e == 0) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
        var key = u.Host;
        lock (_cosmeticCache)
        {
            if (_cosmeticCache.TryGetValue(key, out var hit)) return hit;
        }
        var json = AdblockNative.UrlCosmetic(e, url);
        if (json == null) return null;
        if (_user != 0 && AdblockNative.UrlCosmetic(_user, url) is { } uj) json = MergeCosmetic(json, uj);
        // Extrae "exceptions" y "generichide" sin deserializar todo.
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var gh = doc.RootElement.GetProperty("generichide").GetBoolean();
        var exc = doc.RootElement.GetProperty("exceptions").GetRawText();
        var c = new Cosmetic(json, gh, exc);
        lock (_cosmeticCache)
        {
            _cosmeticCache[key] = c;
            _cosmeticOrder.AddFirst(key);
            if (_cosmeticOrder.Count > 64)
            {
                _cosmeticCache.Remove(_cosmeticOrder.Last!.Value);
                _cosmeticOrder.RemoveLast();
            }
        }
        return c;
    }

    /// <summary>Selectores genéricos para las clases/ids vistos en una página.</summary>
    public static string HiddenSelectors(string classesJson, string idsJson, string exceptionsJson)
    {
        var e = _engine;
        if (e == 0) return "[]";
        var q = $"{{\"classes\":{classesJson},\"ids\":{idsJson},\"exceptions\":{exceptionsJson}}}";
        return AdblockNative.HiddenSelectors(e, q) ?? "[]";
    }

    // ------------------------------------------------------------------ utilidades de dominio

    /// <summary>Dominio registrable aproximado (eTLD+1) para agrupar sitios en los escudos.</summary>
    public static string SiteOf(string host)
    {
        if (string.IsNullOrEmpty(host)) return "";
        host = host.TrimEnd('.');
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        var parts = host.Split('.');
        if (parts.Length <= 2) return host;
        var sld = parts[^2];
        bool twoLevel = sld is "co" or "com" or "org" or "net" or "gob" or "gov" or "edu" or "ac" or "or" or "ne" or "go";
        return twoLevel && parts.Length >= 3 ? string.Join('.', parts[^3..]) : string.Join('.', parts[^2..]);
    }
}
