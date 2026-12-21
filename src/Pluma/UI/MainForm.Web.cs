using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Pestañas WebView2 y todo lo que se engancha a ellas: escudos, scriptlets, modo oscuro.</summary>
partial class MainForm
{
    CoreWebView2Environment? _env;
    string _contentJs = "";
    readonly string _guardKey = "__pl" + Random.Shared.Next(100000, 999999);
    /// <summary>Contraseña de esta ventana para los mensajes de páginas: solo la conoce el script de Jet, no la web.</summary>
    readonly string _pageToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    readonly HashSet<string> _allowOnce = new(StringComparer.OrdinalIgnoreCase);
    readonly System.Windows.Forms.Timer _sleepTimer = new() { Interval = 30_000 };
    static string? _contentJsCache;

    async Task InitBrowserAsync()
    {
        Windows.Add(this);
        FormClosed += (_, _) => Windows.Remove(this);
        ApplyWindowColors();
        // Las pestañas de la sesión anterior se restauran "dormidas": solo la activa se carga.
        bool first = !_started && !IsPrivate;
        if (first) _started = true;
        var startUrl = _startUrl == null ? null : Resolve(_startUrl) ?? _startUrl;
        if (_restore?.Tabs.Count > 0)
        {
            RestoreSession(_restore);
            // Abierto desde un enlace: se añade a lo que ya había, no lo sustituye.
            if (startUrl != null) { _tabs.Add(new Tab { Url = startUrl, Title = "Cargando…", SpaceId = _space, Profile = CurrentSpace.Profile }); _active = _tabs.Count - 1; }
        }
        else _tabs.Add(new Tab { Url = startUrl ?? NewTabUrl, SpaceId = _space });
        if (_tabs.Count == 0) _tabs.Add(new Tab { Url = NewTabUrl, SpaceId = _space });
        if (_active < 0) _active = 0;
        // Primera vez: la bienvenida, delante de todo (la sesión, si la hay, queda detrás).
        if (first && !Store.Settings.WelcomeDone)
        {
            var w = new Tab { Url = WelcomeUrl, Title = "Bienvenido a Jet", SpaceId = _tabs[_active].SpaceId };
            if (_tabs.Count == 1 && _tabs[0].IsNewTab) _tabs[0] = w;
            else { _tabs.Insert(_active + 1, w); _active++; }
        }
        _ready = true;
        LayoutChrome();
        Invalidate();

        _contentJs = _contentJsCache ??= await File.ReadAllTextAsync(Path.Combine(Paths.Assets, "content.js"));
        if (first) ApplyDohPref(); // antes de arrancar el motor (luego ya no lo relee)
        try
        {
            _env = await GetEnvironment();
            Program.Trace("entorno WebView2 listo");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show(this, "Jet usa el motor WebView2 de Windows, y en este equipo no está instalado.\n\n¿Abrir la página de Microsoft para instalarlo? Es gratis.",
                "Falta WebView2", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                OpenFile("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            Close();
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudo iniciar el motor web (WebView2).\n\n" + ex.Message, "Jet", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }
        if (IsDisposed) return;
        Adblock.EngineChanged += OnAdblockChanged;

        // La activa ahora: puede haber cambiado mientras arrancaba el motor.
        if (ActiveTab is not { } t0) return;
        _space = t0.SpaceId;
        LayoutContent(); // crea la vista activa (y sus compañeras si está dividida) y navega
        Program.Trace("primera vista creada, navegando");
        if (t0.IsNewTab) BeginEdit(true);

        _sleepTimer.Tick += (_, _) => SleepIdleTabs();
        _sleepTimer.Start();
        ConfigureCompactPolling();
        if (first) StartSyncTimer();
        if (first) _ = PrefetchBookmarkIcons();

        // Extensiones: el motor recuerda las instaladas; aquí solo se lee la lista para la barra.
        for (int i = 0; AnyProfile == null; i++) { await Task.Delay(50); if (IsDisposed || i > 600) return; }
        if (first) _ = Task.Run(Extensions.CleanTemp);
        await LoadExtensionsAsync();
        if (first) _ = UpdateExtensionsAsync();
        if (first) _ = AutoUpdateAsync();
        Program.Trace("extensiones: " + string.Join(", ", _exts.Select(x => $"{x.Name} {x.Version} {(x.Enabled ? "on" : "off")}")));
    }

    static bool _started;
    bool _ready; // las pestañas ya están en la lista (antes, guardar la sesión la vaciaría)

    void OnAdblockChanged()
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(() => { foreach (var t in _tabs) t.SiteScriptHost = ""; }); } catch (InvalidOperationException) { }
    }

    /// <summary>Un solo motor para todas las ventanas.</summary>
    static Task<CoreWebView2Environment> GetEnvironment()
    {
        if (_envTask is { IsFaulted: false }) return _envTask;
        var opts = new CoreWebView2EnvironmentOptions
        {
            // process-per-site: las pestañas del mismo sitio comparten proceso (menos RAM).
            AdditionalBrowserArguments = (Environment.GetEnvironmentVariable("PLUMA_DEBUG_PORT") is { } dp ? $"--remote-debugging-port={dp} " : "") +
                "--process-per-site --disable-features=msSmartScreenProtection,msWebOOUI,msPdfOOUI --enable-features=OverlayScrollbar",
            Language = "es-ES",
            ScrollBarStyle = CoreWebView2ScrollbarStyle.FluentOverlay,
            AreBrowserExtensionsEnabled = true,
            EnableTrackingPrevention = true,
        };
        return _envTask = CoreWebView2Environment.CreateAsync(null, Paths.Profile, opts);
    }

    // ------------------------------------------------------------------ creación de vistas

    async Task EnsureWebView(Tab tab)
    {
        if (tab.Core != null || _env == null) return;
        if (tab.Creating) { while (tab.Creating) await Task.Delay(10); return; }
        tab.Creating = true;
        try
        {
            var co = _env.CreateCoreWebView2ControllerOptions();
            co.ScriptLocale = "es-ES";
            if (tab.Profile.Length > 0) co.ProfileName = tab.Profile; // espacio con cookies aparte
            if (IsPrivate) co.IsInPrivateModeEnabled = true;           // nada se guarda en disco
            var ctl = await _env.CreateCoreWebView2ControllerAsync(Handle, co);
            if (IsDisposed || !_tabs.Contains(tab)) { ctl.Close(); return; } // cerrada mientras se creaba
            ctl.DefaultBackgroundColor = Theme.Content;
            ctl.IsVisible = false;
            ctl.Bounds = ContentRect;
            tab.Controller = ctl;
            tab.Core = ctl.CoreWebView2;
            Wire(tab);
            if (tab.Muted) tab.Core.IsMuted = true; // silenciada antes de dormirse: sigue así
        }
        catch (Exception ex) when (!IsDisposed) { Program.LogError(ex); }
        finally { tab.Creating = false; }
    }

    readonly HashSet<string> _profilesConfigured = [];

    void Wire(Tab tab)
    {
        var core = tab.Core!;
        var s = core.Settings;
        s.IsStatusBarEnabled = true;
        s.AreDevToolsEnabled = true;
        s.IsZoomControlEnabled = true;
        s.AreBrowserAcceleratorKeysEnabled = true;
        s.IsWebMessageEnabled = true;
        s.AreHostObjectsAllowed = false;
        s.IsPasswordAutosaveEnabled = true;
        s.IsGeneralAutofillEnabled = true;
        s.IsSwipeNavigationEnabled = true;
        s.IsPinchZoomEnabled = true;

        if (_profilesConfigured.Add(tab.Profile)) ApplyColorScheme(core);
        core.SetVirtualHostNameToFolderMapping("jet.local", Paths.Assets, CoreWebView2HostResourceAccessKind.DenyCors);
        var fondos = Path.Combine(Paths.Root, "fondos");
        Directory.CreateDirectory(fondos);
        core.SetVirtualHostNameToFolderMapping("jet.data", fondos, CoreWebView2HostResourceAccessKind.Allow);
        core.DownloadStarting += (_, e) => OnDownloadStarting(tab, e);
        core.PermissionRequested += (_, e) => OnPermissionRequested(e);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => OnResourceRequested(tab, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, e);
        core.NavigationCompleted += (_, e) =>
        {
            tab.Loading = false;
            if (!e.IsSuccess)
            {
                // Cancelada o convertida en descarga: la página de antes sigue ahí, y sus escudos también.
                tab.TopUrl = core.Source;
                tab.ShieldsOff = ShieldsOffFor(Uri.TryCreate(core.Source, UriKind.Absolute, out var su) ? su.Host : "");
            }
            Program.Trace("navegación completada: " + core.Source);
            UpdateSpinner();
            if (e.IsSuccess && !tab.IsNewTab && !tab.IsInternal && !IsPrivate) { Store.AddVisit(core.Source, core.DocumentTitle); tab.LastVisit = core.Source.Split('#')[0]; }
            if (e.IsSuccess && !IsPrivate) MaybeProbeDecoders(core);
            if (e.IsSuccess) CaptureThumb(tab);
            if (tab.IsInternal && !tab.IsNewTab) _ = LoadFavicon(tab); // el icono de Jet, aunque el motor no avise
            InvalidateChrome();
        };
        core.SourceChanged += (_, e) =>
        {
            bool wasNew = tab.IsNewTab;
            tab.Url = core.Source;
            if (e.IsNewDocument)
            {
                if (tab.Url != "about:blank") tab.Committed = true;
                tab.Readerable = false;
                tab.ThemeColor = null;
                _readerOn.Remove(tab);
            }
            else if (!tab.IsInternal && !IsPrivate) RecordSoftVisit(tab, core);
            SessionChanged();
            // Cambia lo que depende de la página: botón de tienda, estrella, barra de marcadores en la pestaña nueva…
            if (tab == ActiveTab) { LayoutChrome(); ApplyAdaptiveColor(); Invalidate(); }
            else if (wasNew != tab.IsNewTab) InvalidateTabs();
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            var title = core.DocumentTitle;
            tab.Title = tab.IsNewTab ? "Nueva pestaña" : string.IsNullOrWhiteSpace(title) ? tab.Host : title;
            if (!tab.IsNewTab && !IsPrivate) Store.UpdateTitle(core.Source, title);
            if (tab == ActiveTab) UpdateWindowTitle();
            SessionChanged();
            InvalidateTabs();
        };
        core.DOMContentLoaded += (_, _) =>
        {
            // Si el script de documento no llegó a tiempo (raro), se inyecta ahora: CSS y modo oscuro siguen valiendo.
            if (!tab.GotHello && tab.SiteScript != null && !tab.IsNewTab) _ = core.ExecuteScriptAsync(tab.SiteScript);
        };
        core.HistoryChanged += (_, _) => { if (tab == ActiveTab) InvalidateToolbar(); };
        core.FaviconChanged += async (_, _) => await LoadFavicon(tab);
        core.IsDocumentPlayingAudioChanged += (_, _) => { tab.Audible = core.IsDocumentPlayingAudio; InvalidateTabs(); };
        core.IsMutedChanged += (_, _) => { tab.Muted = core.IsMuted; InvalidateTabs(); };
        core.ContainsFullScreenElementChanged += (_, _) => { if (tab == ActiveTab) SetFullscreen(core.ContainsFullScreenElement); };
        if (!tab.Floating)
        {
            core.NewWindowRequested += (_, e) => OnNewWindow(tab, e);
            core.WindowCloseRequested += (_, _) => BeginInvoke(() => CloseTab(_tabs.IndexOf(tab)));
        }
        core.WebMessageReceived += (_, e) => OnMessage(tab, e.Source, e.WebMessageAsJson, json => core.PostWebMessageAsJson(json), js => core.ExecuteScriptAsync(js), topFrame: true);
        core.FrameCreated += (_, e) => WireFrame(tab, e.Frame);
        core.ProcessFailed += (_, e) =>
        {
            if (IsDisposed) return;
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) BeginInvoke(RecoverEngine);
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) BeginInvoke(() => OnPageCrashed(tab));
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive && tab == ActiveTab)
                BeginInvoke(() => Toast("Esta página no responde", "Recargar", () => tab.Core?.Reload())); // puede estar solo ocupada: decide el usuario
        };
        core.ContextMenuRequested += (_, e) => OnContextMenu(tab, core, e);

        var ctl = tab.Controller!;
        ctl.AcceleratorKeyPressed += (_, e) =>
        {
            if (e.KeyEventKind is CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown)
            {
                // La acción se ejecuta al salir del aviso del motor: cerrar la pestaña aquí mismo la cerraría a media llamada.
                if (ShortcutFor((Keys)e.VirtualKey | ModifierKeys) is { } run) { e.Handled = true; BeginInvoke(run); }
            }
        };
        ctl.GotFocus += (_, _) =>
        {
            if (_editing) BeginInvoke(EndEdit);
            if (tab != ActiveTab && !tab.Floating) BeginInvoke(() => FocusTile(tab)); // vista dividida: la que tocas pasa a ser la activa
        };
    }

    /// <summary>Vista que no es pestaña (vista flotante, panel lateral): mismos escudos, scripts y modo oscuro.</summary>
    internal Tab WireExternal(CoreWebView2Controller ctl, string profile)
    {
        var tab = new Tab { Controller = ctl, Core = ctl.CoreWebView2, Profile = profile, SpaceId = _space, Floating = true };
        Wire(tab);
        return tab;
    }

    internal Task NavigateExternal(Tab tab, string url) => NavigateTab(tab, url);

    void WireFrame(Tab tab, CoreWebView2Frame frame)
    {
        frame.WebMessageReceived += (_, e) => OnMessage(tab, e.Source, e.WebMessageAsJson, json => frame.PostWebMessageAsJson(json), js => frame.ExecuteScriptAsync(js), topFrame: false);
        frame.FrameCreated += (_, e) => WireFrame(tab, e.Frame);
    }

    void ApplyColorScheme(CoreWebView2 core)
    {
        // Los sitios con tema oscuro propio (YouTube, Google, GitHub…) lo usan directamente.
        var scheme = Store.Settings.Dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Auto;
        foreach (var t in _tabs.Where(t => t.Core != null).GroupBy(t => t.Profile).Select(g => g.First()))
            try { t.Core!.Profile.PreferredColorScheme = scheme; } catch { }
        try { core.Profile.PreferredColorScheme = scheme; } catch { }
    }

    /// <summary>Menú contextual de la página: limpio y con las herramientas de Jet.</summary>
    void OnContextMenu(Tab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var items = e.MenuItems;
        for (int i = items.Count - 1; i >= 0; i--)
            if (items[i].Name is "openLinkInNewWindow" or "share" or "webCapture" or "webSelect") items.RemoveAt(i);
        if (_env == null || tab.IsInternal) return;
        var target = e.ContextMenuTarget;
        CoreWebView2ContextMenuItem Item(string label, Action run)
        {
            var it = _env.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
            it.CustomItemSelected += (_, _) => BeginInvoke(run);
            return it;
        }
        int at = 0;
        if (target.HasLinkUri && target.LinkUri.StartsWith("http", StringComparison.Ordinal))
        {
            var link = target.LinkUri;
            // Tras "Abrir en una pestaña nueva" / "ventana nueva" de Chromium
            at = Math.Min(items.Count, 1);
            items.Insert(at++, Item("Abrir en una ventana nueva", () => { if (IsPrivate) OpenPrivateWindow(link); else OpenNewWindow(link); }));
            items.Insert(at++, Item("Abrir en vista flotante", () => OpenGlance(link, tab)));
            items.Insert(at++, Item("Abrir en vista dividida", () => { if (_tabs.IndexOf(tab) is >= 0 and var i) _active = i; GlanceToSplit(link); }));
            if (!IsPrivate) items.Insert(at++, Item("Abrir en una ventana privada", () => OpenPrivateWindow(link)));
        }
        if (target.HasSelection && target.SelectionText.Trim().Length > 0)
        {
            var text = target.SelectionText.Trim();
            items.Add(_env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            items.Add(Item("Guardar la selección en notas", () => AddToNotes(text, tab)));
        }
        if (!tab.Floating && target.Kind == CoreWebView2ContextMenuTargetKind.Page && !target.HasSelection && !target.HasLinkUri)
        {
            items.Add(_env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            if (tab.Readerable || _readerOn.Contains(tab)) items.Add(Item(_readerOn.Contains(tab) ? "Salir del modo lectura" : "Modo lectura", ToggleReader));
            items.Add(Item("Captura de pantalla", () => Screenshot(false)));
            items.Add(Item("Bloquear un elemento…", StartPicker));
        }
    }

    void AddToNotes(string text, Tab tab)
    {
        var notes = Store.Notes;
        notes.Insert(0, new Note
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            Title = tab.Title.Length > 60 ? tab.Title[..60] : tab.Title,
            Body = text + "\n\n— " + (tab.Core?.Source ?? tab.Url),
            Updated = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        Store.SaveNotes(notes);
        BroadcastToInternal("notes", "null");
        Toast("Guardado en notas", "Ver", () => TogglePanelByUrl(NotesPanel));
    }

    async Task LoadFavicon(Tab tab)
    {
        if (tab.Core == null) return;
        try
        {
            if (tab.IsInternal && !tab.IsNewTab)
            {
                // Páginas propias (ajustes, historial…): el icono de Jet, dibujado y nítido a cualquier escala.
                tab.Favicon?.Dispose();
                tab.Favicon = Icons.LogoBitmap(S(32));
                InvalidateTabs();
                return;
            }
            if (string.IsNullOrEmpty(tab.Core.FaviconUri) || tab.IsNewTab) { tab.Favicon = null; InvalidateTabs(); return; }
            using var stream = await tab.Core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream == null || stream.Length == 0) return;
            using var img = Image.FromStream(stream);
            int sz = S(32);
            var bmp = new Bitmap(sz, sz);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, 0, 0, sz, sz);
            }
            tab.Favicon?.Dispose();
            tab.Favicon = bmp;
            // Copia pequeña para la barra de marcadores (máx. 96 sitios en memoria, ~1 KB cada uno).
            var host = tab.Host;
            if (host.Length > 0 && !IsPrivate && !_favCache.ContainsKey(host)) // las ventanas privadas no dejan rastro
            {
                if (_favCache.Count >= 96) { var k = _favCache.Keys.First(); _favCache[k].Dispose(); _favCache.Remove(k); }
                _favCache[host] = new Bitmap(bmp, S(16), S(16));
                try { Directory.CreateDirectory(FavDir); bmp.Save(Path.Combine(FavDir, host + ".png"), System.Drawing.Imaging.ImageFormat.Png); } catch { }
                if (!_rBar.IsEmpty) Invalidate(_rBar);
            }
            InvalidateTabs();
        }
        catch { }
    }

    // ------------------------------------------------------------------ escudos: red

    static string MapContext(CoreWebView2WebResourceContext c) => c switch
    {
        CoreWebView2WebResourceContext.Stylesheet => "stylesheet",
        CoreWebView2WebResourceContext.Image => "image",
        CoreWebView2WebResourceContext.Media => "media",
        CoreWebView2WebResourceContext.Font => "font",
        CoreWebView2WebResourceContext.Script => "script",
        CoreWebView2WebResourceContext.XmlHttpRequest => "xhr",
        CoreWebView2WebResourceContext.Fetch => "xhr",
        CoreWebView2WebResourceContext.EventSource => "xhr",
        CoreWebView2WebResourceContext.Websocket => "websocket",
        CoreWebView2WebResourceContext.Ping => "ping",
        CoreWebView2WebResourceContext.CspViolationReport => "csp_report",
        CoreWebView2WebResourceContext.Document => "subdocument",
        _ => "other",
    };

    void OnResourceRequested(Tab tab, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (tab.ShieldsOff || !Adblock.IsReady) return;
        var url = e.Request.Uri;
        if (!(url.StartsWith("http", StringComparison.Ordinal) || url.StartsWith("ws", StringComparison.Ordinal))) return;
        var ctx = e.ResourceContext;
        if (ctx == CoreWebView2WebResourceContext.Document && url == tab.PendingNav) return; // marco principal: se trata en NavigationStarting
        var source = tab.TopUrl;
        if (source.Length == 0 || source.StartsWith(NewTabUrl[..20], StringComparison.Ordinal)) return;
        if (url.StartsWith("https://jet.local/", StringComparison.Ordinal)) return;

        var flags = Adblock.Check(url, source, MapContext(ctx), out var redirect);
        if ((flags & AdblockNative.Block) == 0) return;

        if (Program.Tracing) Program.Trace($"bloqueado [{MapContext(ctx)}] {url}  (en {source})");
        var cors = CorsHeaders(e.Request);
        if (redirect != null) e.Response = RedirectResponse(redirect, cors);
        else if (ctx is CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch
                 or CoreWebView2WebResourceContext.Ping or CoreWebView2WebResourceContext.EventSource)
            // Peticiones de datos (telemetría, beacons): respuesta vacía en lugar de error de red.
            // La petición sigue sin salir, pero las páginas que esperan su promesa (p. ej. el
            // consentimiento de Google) no se rompen, y no delata al bloqueador.
            e.Response = _env!.CreateWebResourceResponse(null, 204, "No Content", cors + "Cache-Control: no-store");
        else e.Response = _env!.CreateWebResourceResponse(null, 403, "Blocked", "");
        tab.Blocked++;
        Store.Settings.TotalBlocked++;
        if (tab == ActiveTab) Invalidate(_rShield);
    }

    /// <summary>Cabeceras CORS que aceptan la petición de su origen, con credenciales y preflight incluidos.</summary>
    static string CorsHeaders(CoreWebView2WebResourceRequest req)
    {
        var h = req.Headers;
        var origin = h.Contains("Origin") ? h.GetHeader("Origin") : "";
        if (origin.Length == 0) return "Access-Control-Allow-Origin: *\r\n";
        var sb = new StringBuilder("Access-Control-Allow-Origin: ").Append(origin)
            .Append("\r\nAccess-Control-Allow-Credentials: true\r\nVary: Origin\r\n")
            .Append("Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS\r\n");
        if (h.Contains("Access-Control-Request-Headers"))
            sb.Append("Access-Control-Allow-Headers: ").Append(h.GetHeader("Access-Control-Request-Headers")).Append("\r\n");
        return sb.ToString();
    }

    CoreWebView2WebResourceResponse RedirectResponse(string dataUrl, string cors)
    {
        // data:<mime>[;base64],<contenido>
        int comma = dataUrl.IndexOf(',');
        var meta = comma > 5 ? dataUrl[5..comma] : "text/plain";
        bool b64 = meta.EndsWith(";base64", StringComparison.Ordinal);
        var mime = b64 ? meta[..^7] : meta;
        byte[] body;
        try { body = b64 ? Convert.FromBase64String(dataUrl[(comma + 1)..]) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(dataUrl[(comma + 1)..])); }
        catch { body = []; }
        return _env!.CreateWebResourceResponse(new MemoryStream(body), 200, "OK",
            $"Content-Type: {mime}\r\n{cors}Cache-Control: no-store");
    }

    void OnNavigationStarting(Tab tab, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri;
        tab.PendingNav = uri;
        tab.TopUrl = uri;
        if (!e.IsRedirected) tab.Blocked = 0;
        tab.Loading = true;
        UpdateSpinner();

        Uri.TryCreate(uri, UriKind.Absolute, out var u);
        var host = u?.Host ?? "";
        tab.ShieldsOff = ShieldsOffFor(host);
        tab.GotHello = false;
        // "Reducir animaciones" es para las webs; las pantallas de Jet (bienvenida, ajustes…) conservan las suyas.
        SyncReducedMotion(tab, host != "jet.local");
        SetBackdrop(tab, host);
        // JavaScript por sitio (Información del sitio → JavaScript: Bloquear)
        bool js = SitePerm(host, "javascript") != "block";
        if (tab.Core != null && tab.Core.Settings.IsScriptEnabled != js) tab.Core.Settings.IsScriptEnabled = js;

        // Bloqueo estricto del documento principal (dominios de malware o anuncios puros), como Brave.
        if (!tab.ShieldsOff && Adblock.IsReady && (u?.Scheme is "http" or "https") && !_allowOnce.Contains(host))
        {
            var flags = Adblock.Check(uri, uri, "document", out _);
            if ((flags & AdblockNative.Block) != 0)
            {
                e.Cancel = true;
                tab.Loading = false;
                var target = "https://jet.local/bloqueado.html?u=" + Uri.EscapeDataString(uri);
                BeginInvoke(() => tab.Core?.Navigate(target));
                return;
            }
        }
        _ = RegisterSiteScript(tab, uri, host);
        if (tab == ActiveTab) { _capturingKeys = false; InvalidateChrome(); }
    }

    /// <summary>
    /// Fondo de las páginas que no ponen ninguno: blanco, que es lo que dan por hecho (su texto es negro).
    /// Con el modo oscuro, el del tema: no hay destello y la página se aclara u oscurece entera.
    /// </summary>
    static void SetBackdrop(Tab tab, string host)
    {
        if (tab.Controller is not { } ctl) return;
        bool dark = host == "jet.local" || (Store.Settings.Dark && !Store.Settings.DarkOff.Contains(Adblock.SiteOf(host)));
        var c = dark ? Theme.Content : Color.White;
        if (ctl.DefaultBackgroundColor.ToArgb() != c.ToArgb()) ctl.DefaultBackgroundColor = c;
    }

    /// <summary>
    /// Registra el script de documento para la navegación: scriptlets del sitio (antes que
    /// cualquier script de la página), CSS cosmético, filtros procedurales y modo oscuro.
    /// </summary>
    Task RegisterSiteScript(Tab tab, string url, string host)
    {
        var core = tab.Core;
        if (core == null) return Task.CompletedTask;
        if (host == "jet.local" || host.Length == 0 || !url.StartsWith("http", StringComparison.Ordinal))
        {
            // Páginas internas: sin script.
            if (tab.SiteScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(tab.SiteScriptId);
            tab.SiteScriptId = null;
            tab.SiteScriptHost = "";
            tab.SiteScript = null;
            return Task.CompletedTask;
        }
        bool dark = Store.Settings.Dark && !Store.Settings.DarkOff.Contains(Adblock.SiteOf(host)) && host != "jet.local";
        var st = Store.Settings;
        var perf = $"{{\"codec\":{(st.PerfCodec ? "true" : "false")},\"block\":\"{BlockedCodecs()}\",\"fx\":{(st.PerfNoAutoplay ? "true" : "false")},\"ytq\":{st.PerfYtQuality}}}";
        // Lo que el usuario ha personalizado para este sitio (estilo propio + mods) y su forma de navegar.
        var site = Adblock.SiteOf(host);
        var css = (st.UserStyles.GetValueOrDefault(site, "") + "\n" + Mods.CssFor(site)).Trim();
        var extra = $"\"css\":{JsonSerializer.Serialize(css, StoreJson.Default.String)},\"g\":{(st.Gestures ? "true" : "false")}," +
                    $"\"gl\":\"{st.GlanceModifier}\",\"ap\":{(SitePerm(host, "autoplay") == "block" ? "false" : "true")},\"col\":{(st.AdaptiveColor ? "true" : "false")}";
        var key = $"{host}|{tab.ShieldsOff}|{dark}|{perf}|{extra.GetHashCode()}";
        if (tab.SiteScriptHost == key) return tab.SiteScriptTask ?? Task.CompletedTask;

        string cosmetic = "null";
        string scriptlets = "";
        if (!tab.ShieldsOff && host.Length > 0)
        {
            var c = Adblock.CosmeticFor(url);
            if (c != null)
            {
                cosmetic = c.Json;
                using var doc = JsonDocument.Parse(c.Json);
                scriptlets = doc.RootElement.GetProperty("script").GetString() ?? "";
            }
        }
        var cfg = $"{{\"h\":{JsonSerializer.Serialize(host, StoreJson.Default.String)},\"k\":\"{_guardKey}\",\"tk\":\"{_pageToken}\",\"dark\":{(dark ? "true" : "false")},\"off\":{(tab.ShieldsOff ? "true" : "false")},\"perf\":{perf},{extra},\"c\":{cosmetic}}}";
        var sb = new StringBuilder(_contentJs.Length + cfg.Length + scriptlets.Length + 256);
        if (scriptlets.Length > 0)
        {
            sb.Append("if(location.hostname===").Append(JsonSerializer.Serialize(host, StoreJson.Default.String))
              .Append("&&!window.").Append(_guardKey).Append("s){Object.defineProperty(window,'").Append(_guardKey)
              .Append("s',{value:1});(function(){try{\n").Append(scriptlets).Append("\n}catch(e){}})();}\n");
        }
        sb.Append(_contentJs.Replace("/*CFG*/null", cfg));
        if (host == "chromewebstore.google.com") sb.Append(StoreButtonJs);

        // Quitar el anterior antes de añadir el nuevo: así nunca conviven dos.
        if (tab.SiteScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(tab.SiteScriptId);
        tab.SiteScriptId = null;
        tab.SiteScriptHost = key;
        if (Program.Tracing) File.WriteAllText(Paths.File("ultimo-script.js"), sb.ToString());
        var script = sb.ToString();
        tab.SiteScript = script;
        return tab.SiteScriptTask = Add();

        async Task Add()
        {
            try
            {
                var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                if (tab.SiteScriptHost == key) tab.SiteScriptId = id;
                else core.RemoveScriptToExecuteOnDocumentCreated(id);
            }
            catch { }
        }
    }

    /// <summary>
    /// En la Chrome Web Store: el botón "Añadir a Chrome" de la ficha instala en Jet.
    /// Solo actúa en el marco principal y en fichas de extensión.
    /// </summary>
    const string StoreButtonJs = """
        ;(function(){
          if (window !== window.top || window.__plCws) return; window.__plCws = 1;
          const wv = window.chrome && window.chrome.webview; if (!wv) return;
          const rx = /^(añadir a|agregar a|add to|obtener|get)\b/i;
          document.addEventListener('click', function (e) {
            if (!/\/detail\//.test(location.pathname)) return;
            const b = e.target && e.target.closest && e.target.closest('button,[role=button]');
            if (!b || !rx.test((b.textContent || '').trim())) return;
            e.preventDefault(); e.stopImmediatePropagation();
            wv.postMessage({ t: 'cws' });
          }, true);
        })();
        """;

    bool ShieldsOffFor(string host) => host.Length == 0 || host == "jet.local" || Store.Settings.ShieldsOff.Contains(Adblock.SiteOf(host));

    /// <summary>Navegación iniciada por el navegador: el script del sitio se registra ANTES de navegar,
    /// así los scriptlets corren antes que cualquier script de la página desde la primera carga.</summary>
    async Task NavigateTab(Tab tab, string url)
    {
        if (tab.Core == null) return;
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
        tab.ShieldsOff = ShieldsOffFor(host);
        try { await RegisterSiteScript(tab, url, host); } catch { }
        tab.Core?.Navigate(url);
    }

    /// <summary>
    /// Webs que cambian de página sin recargar (YouTube, X, GitHub…): también van al historial, si te quedas
    /// en esa dirección al menos segundo y medio (las que la cambian sin parar, como los mapas, no lo llenan).
    /// </summary>
    static async void RecordSoftVisit(Tab tab, CoreWebView2 core)
    {
        try
        {
            var src = core.Source;
            int hash = src.IndexOf('#');
            var page = hash >= 0 ? src[..hash] : src;
            if (page == tab.LastVisit) return;
            await Task.Delay(1500);
            if (tab.Core != core || core.Source != src || page == tab.LastVisit) return;
            tab.LastVisit = page;
            Store.AddVisit(src, core.DocumentTitle);
        }
        catch { } // cerrada entretanto
    }

    // ------------------------------------------------------------------ mensajes página <-> navegador

    void OnMessage(Tab? tab, string source, string json, Action<string> reply, Func<string, Task<string>> exec, bool topFrame = true)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("t", out var tEl)) return;
            var t = tEl.GetString();
            // Solo las páginas propias, en el marco principal, pueden usar la API interna.
            bool internalPage = topFrame && source.StartsWith("https://jet.local/", StringComparison.Ordinal);
            if (t == "api") { if (internalPage) HandleApi(tab, root, reply); return; }
            if (tab == null) return;
            bool Trusted() => root.TryGetProperty("tk", out var tk) && tk.ValueKind == JsonValueKind.String && tk.GetString() == _pageToken;
            switch (t)
            {
                case "cid": // clases/ids nuevos en la página -> selectores genéricos a ocultar
                    {
                        if (tab.ShieldsOff) return;
                        var u = root.GetProperty("u").GetString() ?? "";
                        var c = Adblock.CosmeticFor(u);
                        if (c == null || c.GenericHide) return;
                        var sel = Adblock.HiddenSelectors(root.GetProperty("c").GetRawText(), root.GetProperty("i").GetRawText(), c.ExceptionsJson);
                        if (sel != "[]") reply("{\"t\":\"css\",\"s\":" + sel + "}");
                        break;
                    }
                case "init": // iframe de otro dominio: pide sus propios filtros cosméticos
                    {
                        if (tab.ShieldsOff) return;
                        var u = root.GetProperty("u").GetString() ?? "";
                        var c = Adblock.CosmeticFor(u);
                        if (c == null) return;
                        reply("{\"t\":\"init\",\"c\":" + c.Json + "}");
                        using var d2 = JsonDocument.Parse(c.Json);
                        var js = d2.RootElement.GetProperty("script").GetString();
                        if (!string.IsNullOrEmpty(js)) _ = exec("(function(){try{" + js + "}catch(e){}})();");
                        break;
                    }
                case "up":
                    tab.GotHello = true;
                    break;
                case "cws" when source.StartsWith("https://chromewebstore.google.com/", StringComparison.Ordinal):
                    // Botón "Añadir a Chrome" de la propia tienda: instala en Jet.
                    if (Extensions.StoreIdFrom(source) is { } storeId) BeginInvoke(() => InstallFromStore(storeId));
                    break;
                case "mid":
                    tab.LastMiddleClick = DateTime.UtcNow;
                    break;
                case "gesture" when Trusted():
                    OnGesture(root.GetProperty("g").GetString() ?? "");
                    break;
                case "glance" when Store.Settings.GlanceModifier != "off" && Trusted():
                    {
                        var u = root.GetProperty("u").GetString() ?? "";
                        if (u.StartsWith("http", StringComparison.Ordinal)) OpenGlance(u, tab);
                        break;
                    }
                case "color" when topFrame:
                    {
                        var c = root.TryGetProperty("c", out var cEl) ? cEl.GetString() : null;
                        tab.ThemeColor = c != null && c.StartsWith('#') ? Theme.Parse(c, Color.Empty) : null;
                        if (tab.ThemeColor == Color.Empty) tab.ThemeColor = null;
                        if (tab == ActiveTab) ApplyAdaptiveColor();
                        break;
                    }
                case "readerable" when topFrame:
                    {
                        bool v = root.TryGetProperty("v", out var vEl) && vEl.ValueKind == JsonValueKind.True;
                        if (v != tab.Readerable) { tab.Readerable = v; if (tab == ActiveTab) { LayoutChrome(); InvalidateToolbar(); } }
                        break;
                    }
                case "reader" when topFrame:
                    if (_readerOn.Contains(tab)) { _readerOn.Remove(tab); tab.Core?.Reload(); InvalidateToolbar(); }
                    break;
                case "readerPrefs" when topFrame && _readerOn.Contains(tab):
                    {
                        var patch = new System.Text.Json.Nodes.JsonObject();
                        if (root.TryGetProperty("font", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() is "serif" or "sans") patch["readerFont"] = f.GetString();
                        if (root.TryGetProperty("size", out var sz) && sz.TryGetInt32(out var size)) patch["readerSize"] = size;
                        if (root.TryGetProperty("width", out var w) && w.TryGetInt32(out var width)) patch["readerWidth"] = width;
                        Store.PatchSettings(patch);
                        break;
                    }
                case "pick" when topFrame && _pickingIn == tab:
                    {
                        _pickingIn = null;
                        var sel = root.GetProperty("sel").GetString() ?? "";
                        var site = Adblock.SiteOf(tab.Host);
                        if (sel.Length is > 0 and < 2000 && site.Length > 0 && !sel.AsSpan().ContainsAny('\n', '\r') && !sel.StartsWith('+') && !sel.StartsWith('^')) // solo selectores, nunca scripts
                        {
                            Adblock.AddUserRule(site + "##" + sel);
                            foreach (var w in Windows) foreach (var x in w._tabs) x.SiteScriptHost = "";
                            Toast("Elemento bloqueado en " + site, "Deshacer en Ajustes", () => OpenInternal("ajustes.html#anuncios"));
                        }
                        break;
                    }
                case "go" when internalPage:
                    {
                        var target = Resolve(root.GetProperty("u").GetString() ?? "");
                        if (target != null) _ = NavigateTab(tab, target);
                        break;
                    }
                case "proceed" when internalPage:
                    {
                        var target = root.GetProperty("u").GetString() ?? "";
                        if (Uri.TryCreate(target, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                        {
                            _allowOnce.Add(u.Host);
                            _ = NavigateTab(tab, target);
                        }
                        break;
                    }
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------ ventanas nuevas / popups

    async void OnNewWindow(Tab opener, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var popups = SitePerm(opener.Host, "popups");
        // Ventanas que la web abre sola (no por un clic) en un sitio con las ventanas emergentes bloqueadas.
        if (popups == "block" && !e.IsUserInitiated) { e.Handled = true; return; }
        // Popups/popunders hacia dominios de publicidad: se descartan sin abrir nada.
        if (popups != "allow" && !opener.ShieldsOff && Adblock.IsReady && e.Uri.StartsWith("http", StringComparison.Ordinal))
        {
            var flags = Adblock.Check(e.Uri, opener.TopUrl, "document", out _);
            if ((flags & AdblockNative.Block) != 0)
            {
                e.Handled = true;
                opener.Blocked++;
                Store.Settings.TotalBlocked++;
                if (opener == ActiveTab) Invalidate(_rShield);
                return;
            }
        }
        bool background = (ModifierKeys & Keys.Control) != 0 || (DateTime.UtcNow - opener.LastMiddleClick).TotalMilliseconds < 800;
        var def = e.GetDeferral();
        try
        {
            // Se abre a la derecha de quien la abrió (y es su hija en el árbol de pestañas).
            var tab = new Tab { Url = e.Uri, Title = "Cargando…", SpaceId = opener.SpaceId, Profile = opener.Profile, OpenerId = opener.Id };
            if (!opener.Pinned && opener.GroupId != 0) tab.GroupId = opener.GroupId;
            var act = ActiveTab;
            _tabs.Insert(InsertAfterChildren(opener), tab);
            if (act != null) _active = _tabs.IndexOf(act);
            await EnsureWebView(tab);
            e.NewWindow = tab.Core;
            e.Handled = true;
            if (!background) ActivateTab(_tabs.IndexOf(tab));
            else
            {
                tab.HiddenSince = DateTime.UtcNow;
                LayoutTabs(); InvalidateTabs();
                if (_shown.Contains(tab)) LayoutContent(); // pulsada mientras se creaba
            }
        }
        catch (Exception ex) { Program.LogError(ex); }
        finally { def.Complete(); }
    }
}
