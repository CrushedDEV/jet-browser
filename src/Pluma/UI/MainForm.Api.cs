using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>API de las páginas internas (jet.local): ajustes, historial, marcadores, notas…</summary>
partial class MainForm
{
    static JsonNode? N(string json) => JsonNode.Parse(json);
    static string S2(string? s) => JsonSerializer.Serialize(s ?? "", StoreJson.Default.String);

    async void HandleApi(Tab? tab, JsonElement root, Action<string> reply)
    {
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetRawText() : "0";
        var m = root.TryGetProperty("m", out var mEl) ? mEl.GetString() ?? "" : "";
        var a = root.TryGetProperty("a", out var aEl) && aEl.ValueKind == JsonValueKind.Object ? JsonNode.Parse(aEl.GetRawText())!.AsObject() : [];
        string? result = null, error = null;
        try { result = await Api(tab, m, a); }
        catch (Exception ex) { error = ex.Message; }
        try { reply("{\"t\":\"api\",\"id\":" + id + (error != null ? ",\"e\":" + S2(error) : ",\"r\":" + (result ?? "null")) + "}"); }
        catch { } // la página se cerró antes de la respuesta
    }

    static string Str(JsonObject a, string k, string def = "") => a[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : def;
    static long Long(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue<double>(out var d) ? (long)d : 0;

    async Task<string?> Api(Tab? tab, string m, JsonObject a)
    {
        var st = Store.Settings;
        switch (m)
        {
            // ---------------------------------------------------------- ajustes y tema
            case "settings.get": return Store.SettingsJson();
            case "settings.set":
                {
                    if (a["patch"] is not JsonObject patch) return Store.SettingsJson();
                    bool fonts = patch.ContainsKey("uiFont");
                    bool restart = patch.ContainsKey("doh") || patch.ContainsKey("dohCustom");
                    if (patch["layoutPreset"]?.GetValue<string>() is { } preset) { patch.Remove("layoutPreset"); foreach (var (k, v) in Preset(preset)) patch[k] = v; }
                    // Cada clave sustituye su valor entero (la página manda siempre el objeto completo).
                    Store.PatchSettings(patch);
                    ApplySettingsAll(fonts);
                    BroadcastSettings();
                    if (restart) Toast("El DNS seguro se aplicará al reiniciar Jet");
                    return Store.SettingsJson();
                }
            case "theme.get": return Theme.CssVarsJson();
            case "themes.list": return Theme.PresetsJson();
            case "app.info":
                return new JsonObject
                {
                    ["version"] = AppVersion, ["repo"] = RepoUrl, ["engine"] = _env?.BrowserVersionString ?? "", ["adblockLists"] = Adblock.Lists.Length,
                    ["filtersUpdated"] = st.FiltersUpdated == default ? "" : st.FiltersUpdated.ToLocalTime().ToString("d 'de' MMMM, HH:mm", new System.Globalization.CultureInfo("es-ES")),
                }.ToJsonString();
            case "open":
                {
                    var url = Resolve(Str(a, "url"));
                    if (url == null) return "false";
                    if (a["newTab"]?.GetValue<bool>() == true) NewTab(url, true); else if (tab != null && _tabs.Contains(tab)) { ActivateTab(_tabs.IndexOf(tab)); Navigate(url); } else Navigate(url);
                    return "true";
                }
            case "update.check": return await CheckUpdateAsync();
            case "update.restart": BeginInvoke(RestartToUpdate); return "true";
            case "filters.update":
                await Task.Run(() => Adblock.UpdateAsync(Paths.Adblock));
                st.FiltersUpdated = DateTime.UtcNow; Store.SaveSettingsSoon();
                return "true";

            // ---------------------------------------------------------- historial
            case "history.query":
                {
                    var arr = new JsonArray();
                    if (!IsPrivate)
                        foreach (var h in Store.QueryHistory(Str(a, "q"), Long(a, "before"), (int)Math.Max(1, Long(a, "limit"))))
                            arr.Add(new JsonObject { ["url"] = h.Url, ["title"] = h.Title, ["visits"] = h.Visits, ["last"] = h.Last });
                    return arr.ToJsonString();
                }
            case "history.delete":
                Store.DeleteHistory((a["urls"] as JsonArray ?? []).Select(x => x?.GetValue<string>() ?? "").Where(s => s.Length > 0));
                return "true";
            case "history.clear":
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    long since = Str(a, "range") switch { "hora" => now - 3600, "dia" => now - 86400, "semana" => now - 7 * 86400, _ => 0 };
                    Store.ClearHistorySince(since);
                    if (since == 0) { Store.Closed.Clear(); Store.SaveClosed(); await Task.Run(ForgetIcons); }
                    return "true";
                }
            case "closed.list":
                {
                    var arr = new JsonArray();
                    foreach (var c in Store.Closed) arr.Add(new JsonObject { ["url"] = c.Url, ["title"] = c.Title, ["closed"] = c.Closed });
                    return arr.ToJsonString();
                }

            // ---------------------------------------------------------- marcadores
            case "bookmarks.get": return JsonSerializer.Serialize(Store.Bookmarks, StoreJson.Default.BookmarkNode);
            case "bookmarks.save":
                {
                    var root = a["root"]?.Deserialize(StoreJson.Default.BookmarkNode);
                    if (root == null) return "false";
                    Store.SetBookmarks(root);
                    foreach (var w in Windows) { w.LayoutChrome(); w.Invalidate(); }
                    BroadcastToInternal("bookmarks", "null", except: tab);
                    return "true";
                }
            case "bookmarks.sources":
                {
                    var arr = new JsonArray();
                    foreach (var (sid, name) in Import.Sources()) arr.Add(new JsonObject { ["id"] = sid, ["name"] = name });
                    return arr.ToJsonString();
                }
            case "bookmarks.import":
                {
                    var from = Str(a, "from");
                    int count = await Task.Run(() => Import.Run(from));
                    BookmarksChanged();
                    return new JsonObject { ["count"] = count }.ToJsonString();
                }
            case "bookmarks.preview":
                {
                    var (bar, other, have) = await Task.Run(() => Import.Preview(Str(a, "from")));
                    JsonArray Conv(IEnumerable<BookmarkNode> nodes)
                    {
                        var arr = new JsonArray();
                        foreach (var n in nodes)
                        {
                            var o = new JsonObject { ["type"] = n.Type, ["title"] = n.Title };
                            if (n.Type == "link") { o["url"] = n.Url; o["dup"] = n.Url != null && have.Contains(n.Url); }
                            else o["children"] = Conv(n.Children ?? []);
                            arr.Add(o);
                        }
                        return arr;
                    }
                    return new JsonObject { ["name"] = Import.NameOf(Str(a, "from")), ["bar"] = Conv(bar), ["other"] = Conv(other) }.ToJsonString();
                }
            case "bookmarks.importTree":
                {
                    var bar = a["bar"]?.Deserialize(StoreJson.Default.ListBookmarkNode) ?? [];
                    var other = a["other"]?.Deserialize(StoreJson.Default.ListBookmarkNode) ?? [];
                    int n = Import.RunSelected(Str(a, "from"), bar, other);
                    BookmarksChanged();
                    return new JsonObject { ["count"] = n }.ToJsonString();
                }
            case "bookmarks.exportHtml":
                {
                    using var dlg = new SaveFileDialog { FileName = "marcadores-jet.html", Filter = "Página HTML|*.html", Title = "Exportar marcadores" };
                    if (dlg.ShowDialog(this) != DialogResult.OK) return "false";
                    await File.WriteAllTextAsync(dlg.FileName, Import.ExportHtml(), Encoding.UTF8);
                    return "true";
                }

            // ---------------------------------------------------------- notas
            case "notes.get": return JsonSerializer.Serialize(Store.Notes, StoreJson.Default.ListNote);
            case "notes.save":
                {
                    var notes = a["notes"]?.Deserialize(StoreJson.Default.ListNote) ?? [];
                    Store.SaveNotes(notes);
                    BroadcastToInternal("notes", "null", except: tab);
                    return "true";
                }

            // ---------------------------------------------------------- atajos, gestos
            case "shortcuts.list":
                {
                    var arr = new JsonArray();
                    foreach (var ad in Actions)
                    {
                        var def = ad.Keys.Split('|')[0].Replace("Oemcomma", "Comma");
                        var keys = st.Shortcuts.TryGetValue(ad.Id, out var c) ? c : def;
                        arr.Add(new JsonObject { ["id"] = ad.Id, ["name"] = ad.Name, ["keys"] = keys, ["def"] = def });
                    }
                    return arr.ToJsonString();
                }
            case "shortcuts.capture":
                // Mientras la página graba un atajo, Jet no se queda con las teclas.
                _capturingKeys = a["on"]?.GetValue<bool>() == true;
                return "true";
            case "default.status":
                return new JsonObject { ["isDefault"] = DefaultBrowser.IsDefault() }.ToJsonString();
            case "default.set":
                DefaultBrowser.Register();
                DefaultBrowser.OpenWindowsSettings();
                return "true";
            case "action.run":
                RunAction(Str(a, "id"));
                return "true";
            case "debug.barMenu" when Program.Tracing:
                {
                    // Solo pruebas: abre el menú de la primera carpeta de la barra (o el de "»").
                    var folder = Store.BookmarkBar.Children!.FirstOrDefault(c => c.Type == "folder" && (c.Children?.Count ?? 0) > 8);
                    if (Str(a, "which") == "more" || folder == null) ShowBookmarkOverflow();
                    else ShowFolderMenu(folder, PointToScreen(new Point(_rBar.X + S(300), _rBar.Bottom)));
                    return "true";
                }
            case "debug.state" when Program.Tracing:
                {
                    // Solo con PLUMA_TRACE=1: estado de la ventana para pruebas automáticas.
                    var tabs = new JsonArray();
                    foreach (var t in _tabs)
                        tabs.Add(new JsonObject
                        {
                            ["url"] = t.Url, ["title"] = t.Title, ["pinned"] = t.Pinned, ["group"] = t.GroupId, ["space"] = t.SpaceId,
                            ["split"] = t.SplitId, ["loaded"] = t.Core != null, ["readerable"] = t.Readerable, ["active"] = t == ActiveTab,
                            ["bounds"] = $"{t.Bounds.X:0},{t.Bounds.Y:0},{t.Bounds.Width:0},{t.Bounds.Height:0}",
                        });
                    return new JsonObject
                    {
                        ["tabs"] = tabs, ["tiles"] = _tiles.Count, ["content"] = $"{_rContent}", ["toolbar"] = $"{_rToolbar}", ["strip"] = $"{_rStrip}",
                        ["vtabs"] = $"{_rVTabs}", ["bar"] = $"{_rBar}", ["panel"] = $"{_rPanel}", ["panelOpen"] = _openPanel?.Url, ["downloads"] = _downloads.Count,
                        ["spaces"] = _spaces.Count, ["groups"] = _groups.Count, ["windows"] = Windows.Count, ["theme"] = Theme.Hex(Theme.Toolbar),
                        ["tools"] = string.Join(",", _tools.Select(x => x.id)),
                    }.ToJsonString();
                }
            case "actions.list":
                {
                    var arr = new JsonArray();
                    foreach (var ad in Actions) arr.Add(new JsonObject { ["id"] = ad.Id, ["name"] = ad.Name });
                    return arr.ToJsonString();
                }

            // ---------------------------------------------------------- sitios
            case "sites.list":
                {
                    var sites = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    sites.UnionWith(st.SitePerms.Keys); sites.UnionWith(st.UserStyles.Keys); sites.UnionWith(st.ShieldsOff); sites.UnionWith(st.DarkOff);
                    var arr = new JsonArray();
                    foreach (var s in sites)
                    {
                        var perms = new JsonObject();
                        var p = st.SitePerms.GetValueOrDefault(s);
                        foreach (var (key, _) in PermKeys) perms[key] = p?.GetValueOrDefault(key, "ask") ?? "ask";
                        arr.Add(new JsonObject
                        {
                            ["site"] = s, ["shieldsOff"] = st.ShieldsOff.Contains(s), ["darkOff"] = st.DarkOff.Contains(s),
                            ["perms"] = perms, ["css"] = st.UserStyles.GetValueOrDefault(s, ""),
                        });
                    }
                    return arr.ToJsonString();
                }
            case "sites.set":
                {
                    var site = Adblock.SiteOf(Str(a, "site").Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").TrimEnd('/'));
                    var key = Str(a, "key");
                    if (site.Length == 0) throw new InvalidOperationException("Sitio no válido.");
                    switch (key)
                    {
                        case "css":
                            var css = Str(a, "value");
                            if (css.Trim().Length == 0) st.UserStyles.Remove(site); else st.UserStyles[site] = css;
                            break;
                        case "shieldsOff":
                            if (a["value"]?.GetValue<bool>() == true) st.ShieldsOff.Add(site); else st.ShieldsOff.Remove(site);
                            break;
                        case "darkOff":
                            if (a["value"]?.GetValue<bool>() == true) st.DarkOff.Add(site); else st.DarkOff.Remove(site);
                            break;
                        default:
                            if (PermKeys.Any(p => p.key == key)) SetSitePerm(site, key, Str(a, "value", "ask"));
                            break;
                    }
                    Store.SaveSettingsSoon();
                    foreach (var w in Windows) foreach (var t in w._tabs) t.SiteScriptHost = "";
                    return "true";
                }
            case "sites.clearData": ClearSiteData(Adblock.SiteOf(Str(a, "site"))); return "true";

            // ---------------------------------------------------------- reglas, mods
            case "rules.get": return S2(File.Exists(Adblock.RulesPath) ? await File.ReadAllTextAsync(Adblock.RulesPath) : "");
            case "rules.set":
                {
                    await File.WriteAllTextAsync(Adblock.RulesPath, Str(a, "text"));
                    int n = await Task.Run(Adblock.LoadUserRules); // avisa a todas las ventanas (EngineChanged)
                    return new JsonObject { ["count"] = n }.ToJsonString();
                }
            case "mods.list":
                {
                    var arr = new JsonArray();
                    foreach (var md in Mods.All) arr.Add(new JsonObject { ["id"] = md.Id, ["name"] = md.Name, ["version"] = md.Version, ["description"] = md.Description, ["enabled"] = md.Enabled });
                    return arr.ToJsonString();
                }
            case "mods.install":
                {
                    var md = Mods.Install(Str(a, "json"));
                    return new JsonObject { ["id"] = md.Id, ["name"] = md.Name, ["version"] = md.Version, ["description"] = md.Description, ["enabled"] = md.Enabled }.ToJsonString();
                }
            case "mods.toggle":
                Mods.Toggle(Str(a, "id"), a["on"]?.GetValue<bool>() == true);
                ApplySettingsAll(true); BroadcastSettings();
                return "true";
            case "mods.remove":
                Mods.Remove(Str(a, "id"));
                ApplySettingsAll(true); BroadcastSettings();
                return "true";

            // ---------------------------------------------------------- pestaña nueva
            case "ntp.data":
                {
                    var sites = new JsonArray();
                    if (!IsPrivate) foreach (var h in Store.TopSites(8)) sites.Add(new JsonObject { ["url"] = h.Url, ["title"] = string.IsNullOrEmpty(h.Title) ? new Uri(h.Url).Host : h.Title });
                    var dial = new JsonArray();
                    foreach (var d in st.SpeedDial) dial.Add(new JsonObject { ["title"] = d.Title, ["url"] = d.Url });
                    return new JsonObject { ["blocked"] = st.TotalBlocked, ["search"] = SearchName, ["sites"] = sites, ["speedDial"] = dial, ["private"] = IsPrivate }.ToJsonString();
                }
            case "ntp.pickImage":
                {
                    using var dlg = new OpenFileDialog { Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.bmp", Title = "Fondo de la pestaña nueva" };
                    if (dlg.ShowDialog(this) != DialogResult.OK) return new JsonObject { ["ok"] = false }.ToJsonString();
                    var dir = Path.Combine(Paths.Root, "fondos");
                    Directory.CreateDirectory(dir);
                    foreach (var old in Directory.GetFiles(dir)) try { File.Delete(old); } catch { }
                    var name = "fondo-" + DateTime.Now.Ticks + Path.GetExtension(dlg.FileName).ToLowerInvariant();
                    File.Copy(dlg.FileName, Path.Combine(dir, name), true);
                    var url = "https://jet.data/" + name;
                    Store.PatchSettings(new JsonObject { ["ntpImage"] = url, ["ntpBackground"] = "imagen" });
                    BroadcastSettings();
                    return new JsonObject { ["ok"] = true, ["url"] = url }.ToJsonString();
                }

            // ---------------------------------------------------------- sincronización y datos
            case "sync.pickFolder":
                {
                    using var dlg = new FolderBrowserDialog { Description = "Carpeta para sincronizar (OneDrive, Google Drive, Dropbox…)", UseDescriptionForTitle = true };
                    if (dlg.ShowDialog(this) != DialogResult.OK) return new JsonObject { ["folder"] = st.SyncFolder }.ToJsonString();
                    Store.PatchSettings(new JsonObject { ["syncFolder"] = dlg.SelectedPath });
                    StartSyncTimer();
                    BroadcastSettings();
                    return new JsonObject { ["folder"] = dlg.SelectedPath }.ToJsonString();
                }
            case "sync.now":
                {
                    try
                    {
                        var msg = await Task.Run(Sync.RunAsync);
                        ApplySettingsAll(); BookmarksChanged(); BroadcastToInternal("notes", "null");
                        return new JsonObject { ["ok"] = true, ["message"] = msg }.ToJsonString();
                    }
                    catch (Exception ex) { return new JsonObject { ["ok"] = false, ["message"] = ex.Message }.ToJsonString(); }
                }
            case "data.clear":
                {
                    var kinds = (a["kinds"] as JsonArray ?? []).Select(x => x?.GetValue<string>() ?? "").ToHashSet();
                    await ClearData(kinds.Contains("historial"), kinds.Contains("cookies"), kinds.Contains("cache"), kinds.Contains("descargas"));
                    return "true";
                }
        }
        throw new InvalidOperationException("Función desconocida: " + m);
    }

    /// <summary>Diseños rápidos: un conjunto de ajustes de disposición.</summary>
    static IEnumerable<(string, JsonNode?)> Preset(string id) => id switch
    {
        "vertical" => [("tabLayout", "izquierda"), ("verticalCollapsed", false), ("compact", false), ("bookmarksBar", "nunca"), ("mica", false)],
        "minimal" => [("tabLayout", "arriba"), ("compact", true), ("bookmarksBar", "nunca"), ("toolbar", new JsonArray("atras", "recargar"))],
        "arc" => [("tabLayout", "izquierda"), ("verticalCollapsed", false), ("compact", false), ("bookmarksBar", "nunca"), ("mica", true), ("radius", 12),
                  ("toolbar", new JsonArray("atras", "adelante", "recargar", "extensiones"))],
        _ => [("tabLayout", "arriba"), ("compact", false), ("bookmarksBar", "nueva"), ("mica", false), ("radius", 8),
              ("toolbar", new JsonArray("atras", "adelante", "recargar", "extensiones", "oscuro"))], // brave
    };

    // ------------------------------------------------------------------ versión y novedades

    public const string RepoUrl = Updater.RepoUrl;
    public static string AppVersion => Updater.Show(Updater.Current);

    static async Task<string> CheckUpdateAsync()
    {
        var r = await Updater.CheckAsync();
        return new JsonObject { ["newer"] = r.Newer, ["latest"] = r.Latest, ["ready"] = r.Ready, ["url"] = RepoUrl + "/releases/latest" }.ToJsonString();
    }

    /// <summary>Al poco de abrir y dos veces al día: si hay versión nueva se prepara sola. Se puede apagar en Ajustes → Acerca de.</summary>
    static async Task AutoUpdateAsync()
    {
        _ = Task.Run(Updater.Clean);
        await Task.Delay(Program.Tracing ? 3_000 : 40_000); // no compite con el arranque
        Version? told = null;
        while (true)
        {
            try
            {
                if (Store.Settings.AutoUpdate && (Program.Tracing || (DateTime.UtcNow - Store.Settings.UpdateChecked).TotalHours > 6))
                {
                    var r = await Updater.CheckAsync();
                    Store.Settings.UpdateChecked = DateTime.UtcNow;
                    Store.SaveSettingsSoon();
                    Program.Trace($"actualización: última {r.Latest}, nueva {r.Newer}, preparada {r.Ready}");
                }
                if (Updater.Ready is { } v && v != told && Windows.LastOrDefault(w => !w.IsDisposed) is { } win)
                {
                    told = v;
                    // Reiniciar recupera las pestañas; si el usuario no las guarda entre sesiones, no se le propone.
                    if (Store.Settings.RestoreSession) win.Toast($"Jet {Updater.Show(v)} se instalará al cerrar", "Reiniciar ahora", win.RestartToUpdate);
                    else win.Toast($"Jet {Updater.Show(v)} se instalará al cerrar");
                }
            }
            catch (Exception ex) { Program.Trace("actualización: " + ex.Message); } // sin conexión: ya se mirará
            await Task.Delay(TimeSpan.FromHours(12));
        }
    }

    void RestartToUpdate()
    {
        Updater.Restart = true;
        Quit();
        if (Windows.Count > 0) Updater.Restart = false; // se ha echado atrás (descargas en curso)
    }

    // ------------------------------------------------------------------ avisos a las páginas internas

    void BroadcastToInternal(string name, string dataJson, Tab? except = null)
    {
        var msg = "{\"t\":\"event\",\"name\":" + S2(name) + ",\"data\":" + dataJson + "}";
        foreach (var w in Windows)
        {
            foreach (var t in w._tabs)
                if (t != except && t.Core != null && (t.Core.Source?.StartsWith("https://jet.local/", StringComparison.Ordinal) ?? false))
                    try { t.Core.PostWebMessageAsJson(msg); } catch { }
            foreach (var (url, v) in w._panelViews)
                if (url.StartsWith("https://jet.local/", StringComparison.Ordinal) && v.ctl != null)
                    try { v.ctl.CoreWebView2.PostWebMessageAsJson(msg); } catch { }
        }
    }

    void BroadcastSettings() => BroadcastToInternal("settings", Store.SettingsJson());

    // ------------------------------------------------------------------ permisos de sitios

    void OnPermissionRequested(CoreWebView2PermissionRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u)) return;
        var key = e.PermissionKind switch
        {
            CoreWebView2PermissionKind.Camera => "camera",
            CoreWebView2PermissionKind.Microphone => "microphone",
            CoreWebView2PermissionKind.Geolocation => "location",
            CoreWebView2PermissionKind.Notifications => "notifications",
            _ => null,
        };
        if (key == null) return;
        switch (SitePerm(u.Host, key))
        {
            case "allow": e.State = CoreWebView2PermissionState.Allow; break;
            case "block": e.State = CoreWebView2PermissionState.Deny; break;
        }
    }

    // ------------------------------------------------------------------ DNS seguro

    /// <summary>
    /// DNS sobre HTTPS: el motor lo lee de su archivo "Local State" al arrancar (como Chrome y Edge),
    /// así que se escribe ahí antes de crear el entorno. Comprobado con one.one.one.one/help.
    /// </summary>
    static void ApplyDohPref()
    {
        try
        {
            var st = Store.Settings;
            var template = st.Doh switch
            {
                "cloudflare" => "https://chrome.cloudflare-dns.com/dns-query",
                "google" => "https://dns.google/dns-query{?dns}",
                "quad9" => "https://dns.quad9.net/dns-query",
                "custom" when st.DohCustom.StartsWith("https://", StringComparison.Ordinal) => st.DohCustom.Trim(),
                _ => null,
            };
            var path = Path.Combine(Paths.Profile, "EBWebView", "Local State");
            if (!File.Exists(path)) { if (template == null) return; Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{}"); }
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject state) return;
            var current = state["dns_over_https"]?.ToJsonString();
            if (template == null) state.Remove("dns_over_https"); // por defecto: el motor decide (modo automático)
            else state["dns_over_https"] = new JsonObject { ["mode"] = "secure", ["templates"] = template };
            if (state["dns_over_https"]?.ToJsonString() == current) return;
            // Atómico: este archivo guarda también la clave que cifra cookies y contraseñas; no puede quedar a medias.
            File.WriteAllText(path + ".jet", state.ToJsonString());
            File.Move(path + ".jet", path, true);
        }
        catch (Exception ex) { Program.Trace("doh: " + ex.Message); }
    }

    // ------------------------------------------------------------------ borrar datos

    async Task ClearData(bool history, bool cookies, bool cache, bool downloads)
    {
        if (history) { Store.ClearHistory(); Store.Closed.Clear(); Store.SaveClosed(); ForgetIcons(); foreach (var w in Windows) w._closed.Clear(); }
        if (downloads) { Store.Downloads.Clear(); Store.SaveDownloads(); }
        // Todos los perfiles cargados: los espacios con cookies aparte también se borran.
        var profiles = Windows.Append(this).Distinct().SelectMany(w => w._tabs).Where(t => t.Core != null).GroupBy(t => t.Profile).Select(g => g.First().Core!.Profile).ToList();
        CoreWebView2BrowsingDataKinds kinds = 0;
        if (cookies) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage;
        if (cache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
        if (history) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
        if (downloads) kinds |= CoreWebView2BrowsingDataKinds.DownloadHistory;
        if (kinds != 0) foreach (var profile in profiles) try { await profile.ClearBrowsingDataAsync(kinds); } catch (Exception ex) { Program.LogError(ex); }
    }

    bool _exitCleared;
    bool NeedsExitClear => !IsPrivate && !_exitCleared && Store.Settings.ClearOnExit is { } c && (c.Cookies || c.History || c.Cache || c.Downloads) && _tabs.Any(t => t.Core != null);

    async void ClearOnExitThenClose()
    {
        var c = Store.Settings.ClearOnExit;
        try { await ClearData(c.History, c.Cookies, c.Cache, c.Downloads).WaitAsync(TimeSpan.FromSeconds(4)); } catch { }
        _exitCleared = true;
        Close();
    }

    // ------------------------------------------------------------------ sincronización periódica

    System.Windows.Forms.Timer? _syncTimer;

    void StartSyncTimer()
    {
        if (IsPrivate || Sync.Folder == null) { _syncTimer?.Dispose(); _syncTimer = null; return; }
        if (_syncTimer != null) return;
        _syncTimer = new System.Windows.Forms.Timer { Interval = 10_000 };
        _syncTimer.Tick += async (_, _) =>
        {
            _syncTimer!.Interval = 10 * 60_000; // la primera a los 10 s; luego cada 10 min
            try
            {
                var msg = await Task.Run(Sync.RunAsync);
                if (!msg.StartsWith("Todo")) { ApplySettingsAll(); BookmarksChanged(); BroadcastToInternal("notes", "null"); }
            }
            catch (Exception ex) { Program.Trace("sync: " + ex.Message); }
        };
        _syncTimer.Start();
    }
}
