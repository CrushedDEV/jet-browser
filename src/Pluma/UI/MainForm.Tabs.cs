using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Pluma.Browser;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>Pestañas: disposición, grupos, espacios, árbol, vista dividida, menús y reposo.</summary>
partial class MainForm
{
    List<Tab> _visible = [];
    readonly List<(int gid, Rectangle r)> _groupChips = [];
    readonly List<TabGroup> _groups = [];
    readonly List<Space> _spaces = [new Space { Id = "principal", Name = "Principal" }];
    string _space = "principal";
    int _vContentH;

    // Vista dividida
    readonly List<(Tab tab, Rectangle r)> _tiles = [];
    readonly List<Rectangle> _dividers = [];
    readonly Dictionary<int, float[]> _splitRatios = [];
    readonly HashSet<Tab> _shown = [];

    Space CurrentSpace => _spaces.FirstOrDefault(s => s.Id == _space) ?? _spaces[0];
    Rectangle ContentRect => _rContent;
    IEnumerable<Tab> ShownTabs() => _shown;

    // ------------------------------------------------------------------ disposición

    Rectangle _rTabsClip;   // hueco de la tira donde se ven las pestañas
    bool _stripOverflow;    // no caben: la tira se desplaza para que la activa esté siempre a la vista
    float _stripScroll;

    void UpdateWindowTitle()
    {
        var t = ActiveTab;
        var title = (t == null || t.IsNewTab ? "" : t.Title + " — ") + (IsPrivate ? "Jet (privada)" : "Jet");
        if (Text != title) Text = title; // lo que se ve en la barra de tareas y en Alt+Tab
    }

    void LayoutTabs()
    {
        SessionChanged();
        UpdateWindowTitle();
        _stripOverflow = false;
        _visible = _tabs.Where(t => t.SpaceId == _space).ToList();
        foreach (var t in _tabs) t.Bounds = RectangleF.Empty;
        _groupChips.Clear();
        _rSpaceBtn = _rNewTab = _rVToggle = Rectangle.Empty;
        if (!_rStrip.IsEmpty) LayoutStrip();
        else if (!_rVTabs.IsEmpty) LayoutVertical();
    }

    bool GroupCollapsed(int gid) => _groups.FirstOrDefault(g => g.Id == gid)?.Collapsed == true;

    void LayoutStrip()
    {
        int h = S(TabH), top = S((StripH - TabH) / 2f), gap = S(2), left = S(8);
        if (_spaces.Count > 1) { _rSpaceBtn = new Rectangle(left, top, S(34), h); left += S(38); }
        int right = _rMin.X - S(8) - S(36) - S(28) - (IsPrivate ? S(96) : 0);
        int pinnedW = S(TabH + 8);

        bool Hidden(Tab t) => t.GroupId != 0 && !t.Pinned && GroupCollapsed(t.GroupId) && t != ActiveTab;
        var chipW = new Dictionary<int, int>();
        foreach (var gid in _visible.Where(t => t.GroupId != 0 && !t.Pinned).Select(t => t.GroupId).Distinct())
        {
            var grp = _groups.FirstOrDefault(g => g.Id == gid);
            chipW[gid] = grp == null || grp.Name.Length == 0 ? S(14) : Math.Min(S(140), TextRenderer.MeasureText(grp.Name, _fSmall).Width + S(18));
        }
        int pinned = _visible.Count(t => t.Pinned);
        int normal = Math.Max(1, _visible.Count(t => !t.Pinned && !Hidden(t)));
        int avail = right - left - pinned * (pinnedW + gap) - chipW.Values.Sum(w => w + gap) - gap * normal;
        float w = Math.Clamp(avail / (float)normal, Sf(TabMinW), Sf(Store.Settings.TabMaxWidth));

        float x = left;
        int lastGroup = 0;
        foreach (var t in _visible)
        {
            if (!t.Pinned && t.GroupId != 0 && t.GroupId != lastGroup && chipW.TryGetValue(t.GroupId, out var cw))
            {
                _groupChips.Add((t.GroupId, new Rectangle((int)x, top + (h - S(22)) / 2, cw, S(22))));
                x += cw + gap;
            }
            lastGroup = t.Pinned ? 0 : t.GroupId;
            if (Hidden(t)) continue;
            float tw = t.Pinned ? pinnedW : w;
            t.Bounds = new RectangleF(x, top, tw, h);
            x += tw + gap;
        }
        _rTabsClip = new Rectangle(left, 0, Math.Max(0, right - left), S(StripH));
        if (x - gap > right + 1)
        {
            _stripOverflow = true;
            float max = x - gap - right;
            if (ActiveTab is { } a && !a.Bounds.IsEmpty && !_draggingTab)
            {
                if (a.Bounds.X - _stripScroll < left) _stripScroll = a.Bounds.X - left;
                if (a.Bounds.Right - _stripScroll > right) _stripScroll = a.Bounds.Right - right;
            }
            _stripScroll = Math.Clamp(_stripScroll, 0, max);
            foreach (var t in _visible) if (!t.Bounds.IsEmpty) t.Bounds = t.Bounds with { X = t.Bounds.X - _stripScroll };
            for (int i = 0; i < _groupChips.Count; i++) _groupChips[i] = (_groupChips[i].gid, _groupChips[i].r with { X = _groupChips[i].r.X - (int)_stripScroll });
            x = right;
        }
        else _stripScroll = 0;
        int nb = S(28);
        _rNewTab = new Rectangle((int)(x + S(4)), top + (h - nb) / 2, nb, nb);
    }

    void LayoutVertical()
    {
        var r = _rVTabs;
        int pad = S(6), x = r.X + pad, w = r.Width - 2 * pad, gap = S(2), rowH = S(TabH);
        int y = r.Y + S(8) - _vScroll;
        bool collapsed = VCollapsed;
        if (_spaces.Count > 1) { _rSpaceBtn = new Rectangle(x, y, collapsed ? w : S(34), S(34)); y += S(40); }

        // Fijadas: cuadrícula de iconos
        var pinned = _visible.Where(t => t.Pinned).ToList();
        if (pinned.Count > 0)
        {
            int cell = collapsed ? w : S(TabH + 12);
            int cols = collapsed ? 1 : Math.Max(1, (w + gap) / (cell + gap));
            for (int i = 0; i < pinned.Count; i++)
                pinned[i].Bounds = new RectangleF(x + (i % cols) * (cell + gap), y + (i / cols) * (rowH + gap), cell, rowH);
            y += ((pinned.Count + cols - 1) / cols) * (rowH + gap) + S(6);
        }
        _rNewTab = new Rectangle(x, y, w, rowH);
        y += rowH + S(6);

        // Árbol: profundidad y ocultación de las hijas plegadas
        _treeParents.Clear();
        var normal = _visible.Where(t => !t.Pinned).ToList();
        var byId = normal.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var index = normal.Select((t, i) => (t, i)).ToDictionary(p => p.t, p => p.i);
        Tab? Parent(Tab t) => Store.Settings.TreeTabs && t.OpenerId != 0 && byId.TryGetValue(t.OpenerId, out var p) && index[p] < index[t] && p.GroupId == t.GroupId ? p : null;
        foreach (var t in normal)
        {
            int d = 0; var p = Parent(t);
            if (p != null) _treeParents.Add(p);
            while (p != null && d < 8) { d++; p = Parent(p); }
            t.Depth = Math.Min(d, 4);
        }
        bool HiddenByTree(Tab t)
        {
            for (var p = Parent(t); p != null; p = Parent(p)) if (p.TreeCollapsed) return true;
            return false;
        }

        int lastGroup = 0;
        foreach (var t in normal)
        {
            if (t.GroupId != 0 && t.GroupId != lastGroup)
            {
                _groupChips.Add((t.GroupId, new Rectangle(x, y, w, S(28))));
                y += S(30);
            }
            lastGroup = t.GroupId;
            if ((t.GroupId != 0 && GroupCollapsed(t.GroupId) && t != ActiveTab) || (HiddenByTree(t) && t != ActiveTab)) continue;
            int indent = collapsed ? 0 : (t.GroupId != 0 ? S(8) : 0) + t.Depth * S(14);
            t.Bounds = new RectangleF(x + indent, y, w - indent, rowH);
            y += rowH + gap;
        }
        _vContentH = y + _vScroll - r.Y;
        _rVToggle = collapsed
            ? new Rectangle(r.X + (r.Width - S(30)) / 2, r.Bottom - S(38), S(30), S(30))
            : new Rectangle(r.Right - pad - S(30), r.Bottom - S(38), S(30), S(30));
    }

    readonly HashSet<Tab> _treeParents = []; // con hijas debajo; se calcula al colocar, no en cada pintado
    bool HasTreeChildren(Tab t) => _treeParents.Contains(t);

    /// <summary>Coloca la vista (o vistas, si está dividida) en la zona de contenido.</summary>
    void LayoutContent()
    {
        _tiles.Clear();
        _dividers.Clear();
        var t = ActiveTab;
        var shown = new List<Tab>();
        if (t != null)
        {
            var group = t.SplitId != 0 ? _visible.Where(x => x.SplitId == t.SplitId).Take(4).ToList() : [t];
            if (group.Count < 2 || _rContent.Width < S(420) || (_fullscreen && t.Core?.ContainsFullScreenElement == true)) group = [t]; // un vídeo a pantalla completa ocupa toda
            var rc = _rContent;
            int gap = S(6);
            if (group.Count == 1) _tiles.Add((t, rc));
            else if (group.Count == 4)
            {
                int hw = (rc.Width - gap) / 2, hh = (rc.Height - gap) / 2;
                for (int i = 0; i < 4; i++)
                    _tiles.Add((group[i], new Rectangle(rc.X + (i % 2) * (hw + gap), rc.Y + (i / 2) * (hh + gap), hw, hh)));
            }
            else
            {
                var ratios = _splitRatios.TryGetValue(t.SplitId, out var rr) && rr.Length == group.Count ? rr : Enumerable.Repeat(1f / group.Count, group.Count).ToArray();
                _splitRatios[t.SplitId] = ratios;
                int usable = rc.Width - gap * (group.Count - 1);
                int x = rc.X;
                for (int i = 0; i < group.Count; i++)
                {
                    int w = i == group.Count - 1 ? rc.Right - x : (int)(usable * ratios[i]);
                    _tiles.Add((group[i], new Rectangle(x, rc.Y, w, rc.Height)));
                    x += w;
                    if (i < group.Count - 1) { _dividers.Add(new Rectangle(x, rc.Y, gap, rc.Height)); x += gap; }
                }
            }
            shown = _tiles.Select(x => x.tab).ToList();
        }
        bool min = WindowState == FormWindowState.Minimized;
        // Primero se enseña la nueva y luego se esconde la anterior: el cambio de pestaña no parpadea.
        var hide = _shown.Where(o => !shown.Contains(o)).ToList();
        foreach (var old in hide) _shown.Remove(old);
        foreach (var (tab, r) in _tiles)
        {
            _shown.Add(tab);
            tab.HiddenSince = DateTime.MaxValue;
            if (tab.Controller != null)
            {
                tab.Controller.Bounds = r;
                if (!min && !tab.Controller.IsVisible)
                {
                    try { tab.Core!.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
                    tab.Suspended = false;
                    tab.Controller.IsVisible = true;
                }
            }
            else if (!tab.Creating) _ = CreateAndShow(tab);
        }
        foreach (var old in hide)
        {
            old.HiddenSince = DateTime.UtcNow;
            if (old.Controller == null) continue;
            old.Controller.IsVisible = false;
            try { old.Core!.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { }
        }
        _glance?.Reposition();
    }

    async Task CreateAndShow(Tab tab)
    {
        await EnsureWebView(tab);
        if (tab.Core == null) return;
        _ = NavigateTab(tab, tab.Url.Length > 0 ? tab.Url : NewTabUrl);
        if (_shown.Contains(tab)) LayoutContent();
        if (tab == ActiveTab && !_editing && Form.ActiveForm == this) tab.Controller!.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    // ------------------------------------------------------------------ gestión básica

    void NewTab(string? url, bool activate, Tab? after = null, int opener = 0)
    {
        var tab = new Tab { Url = url ?? NewTabUrl, SpaceId = _space, Profile = CurrentSpace.Profile, OpenerId = opener };
        int pos;
        if (after != null) pos = InsertAfterChildren(after);
        else if (Store.Settings.NewTabPosition == "junto" && ActiveTab is { } a && a.SpaceId == _space) pos = InsertAfterChildren(a);
        else pos = _tabs.Count;
        if (after != null && after.GroupId != 0 && !after.Pinned) tab.GroupId = after.GroupId;
        var act = ActiveTab;
        _tabs.Insert(pos, tab);
        if (act != null) _active = _tabs.IndexOf(act);
        LayoutTabs();
        if (activate) ActivateTab(_tabs.IndexOf(tab));
        else { tab.HiddenSince = DateTime.UtcNow; InvalidateTabs(); }
        if (url == null && activate) BeginEdit(true);
    }

    int InsertAfterChildren(Tab parent)
    {
        int i = _tabs.IndexOf(parent) + 1;
        if (i == 0) return _tabs.Count;                                    // la abrió un panel o la vista flotante
        if (parent.Pinned) while (i < _tabs.Count && _tabs[i].Pinned) i++; // las fijadas no se separan
        while (i < _tabs.Count && _tabs[i].OpenerId == parent.Id) i++;
        return i;
    }

    void ActivateTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var prev = ActiveTab;
        var tab = _tabs[index];
        if (tab.SpaceId != _space) { _space = tab.SpaceId; }
        if (_fullscreen && prev != tab && prev?.Core?.ContainsFullScreenElement == true)
        {
            SetFullscreen(false); // el vídeo se queda en su pestaña, en su tamaño normal
            _ = prev.Core.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen()");
        }
        if (prev != tab) _capturingKeys = false; // se estaba grabando un atajo en Ajustes
        _active = index;
        if (_editing && prev != tab) EndEdit();
        tab.LastActive = DateTime.UtcNow;
        HideTabPreview();
        LayoutChrome();       // incluye LayoutContent: muestra la vista (o vistas) y oculta las demás
        ApplyAdaptiveColor();
        Invalidate();
        if (tab.Controller != null && !_editing) tab.Controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    /// <summary>Foco en otra vista de la pantalla dividida: pasa a ser la activa sin reordenar.</summary>
    void FocusTile(Tab tab)
    {
        if (tab == ActiveTab || !_shown.Contains(tab)) return;
        _active = _tabs.IndexOf(tab);
        tab.LastActive = DateTime.UtcNow;
        LayoutToolbar(S(BtnSize));
        ApplyAdaptiveColor();
        Invalidate();
    }

    void CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var tab = _tabs[index];
        if (!tab.IsNewTab && !IsPrivate)
        {
            Store.AddClosed(tab.Source() ?? tab.Url, tab.Title);
        }
        else if (!tab.IsNewTab) _closed.Push((tab.Url, tab.Title)); // ventana privada: solo en memoria
        bool wasActive = tab == ActiveTab;
        var activeBefore = ActiveTab;
        _tabs.RemoveAt(index);
        _shown.Remove(tab);
        _readerOn.Remove(tab);
        foreach (var c in _tabs.Where(c => c.OpenerId == tab.Id)) c.OpenerId = tab.OpenerId; // los hijos suben un nivel
        if (tab.SplitId != 0 && _tabs.Count(x => x.SplitId == tab.SplitId) == 1)
            foreach (var x in _tabs.Where(x => x.SplitId == tab.SplitId)) x.SplitId = 0;
        CloseView(tab.Controller);
        tab.Unload();
        tab.Favicon?.Dispose(); tab.Favicon = null;
        tab.Thumb?.Dispose(); tab.Thumb = null;
        CleanGroups();
        _hover = default;

        var inSpace = _tabs.Where(t => t.SpaceId == _space).ToList();
        if (_tabs.Count == 0 || inSpace.Count == 0)
        {
            if (_tabs.Count == 0 && !IsPrivate && _spaces.Count == 1) { Close(); return; }
            if (_tabs.Count == 0) { Close(); return; }
            NewTab(null, true);
            return;
        }
        if (wasActive)
        {
            // Como Chrome: la de la derecha; si no hay, la de la izquierda (dentro del espacio).
            var next = _tabs.Skip(Math.Min(index, _tabs.Count - 1)).FirstOrDefault(t => t.SpaceId == _space)
                       ?? _tabs.Take(index).LastOrDefault(t => t.SpaceId == _space) ?? inSpace[0];
            ActivateTab(_tabs.IndexOf(next));
        }
        else
        {
            _active = activeBefore != null ? _tabs.IndexOf(activeBefore) : 0;
            LayoutChrome();
            Invalidate();
        }
        UpdateSpinner();
    }

    void CycleTab(int dir)
    {
        var vis = _tabs.Where(t => t.SpaceId == _space).ToList();
        if (vis.Count < 2 || ActiveTab == null) return;
        int i = vis.IndexOf(ActiveTab);
        ActivateTab(_tabs.IndexOf(vis[(i + dir + vis.Count) % vis.Count]));
    }

    void ReopenClosed()
    {
        if (_closed.Count > 0) { var (url, _) = _closed.Pop(); NewTab(url, true); return; }
        if (!IsPrivate && Store.Closed.Count > 0) { var c = Store.Closed[0]; Store.Closed.RemoveAt(0); Store.SaveClosed(); NewTab(c.Url, true); }
    }

    void Navigate(string url)
    {
        var tab = ActiveTab;
        if (tab == null) { NewTab(url, true); return; }
        tab.Url = url;
        if (tab.Core == null) { LayoutContent(); return; }
        _ = NavigateTab(tab, url);
    }

    void ReloadOrStop()
    {
        var t = ActiveTab;
        if (t?.Core == null) return;
        if (t.Loading) t.Core.Stop(); else t.Core.Reload();
    }

    /// <summary>Recargar sin caché: todo se vuelve a pedir a la web, como Ctrl+F5 en Chrome.</summary>
    async void ReloadHard()
    {
        if (ActiveTab?.Core is not { } core) return;
        try { await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"); }
        catch { core.Reload(); }
    }

    void ToggleMute(Tab t)
    {
        if (t.Core == null) return;
        t.Core.IsMuted = !t.Core.IsMuted;
    }

    void UpdateSpinner()
    {
        bool any = WindowState != FormWindowState.Minimized && _tabs.Any(t => t.Loading && !t.IsNewTab && t.SpaceId == _space);
        if (any && !_spinTimer.Enabled) _spinTimer.Start();
        else if (!any && _spinTimer.Enabled) { _spinTimer.Stop(); InvalidateTabs(); }
    }

    void Pin(Tab t, bool on)
    {
        var act = ActiveTab ?? t;
        t.Pinned = on;
        if (on) { t.GroupId = 0; t.SplitId = 0; }
        _tabs.Remove(t);
        int lastPinned = _tabs.FindLastIndex(x => x.Pinned && x.SpaceId == t.SpaceId);
        int firstInSpace = _tabs.FindIndex(x => x.SpaceId == t.SpaceId);
        _tabs.Insert(lastPinned >= 0 ? lastPinned + 1 : Math.Max(0, firstInSpace), t);
        _active = Math.Max(0, _tabs.IndexOf(act)); // el índice de la activa cambia al reordenar
        LayoutChrome(); Invalidate();
    }

    // ------------------------------------------------------------------ arrastrar pestañas

    void DragTab(int mouse)
    {
        var t = ActiveTab;
        if (t == null || t.Bounds.IsEmpty) return;
        float size = Horizontal ? t.Bounds.Width : t.Bounds.Height;
        float start = Horizontal ? t.Bounds.X : t.Bounds.Y;
        t.AnimX = start + (mouse - (Horizontal ? _pressPt.X : _pressPt.Y));
        float center = t.AnimX + size / 2;
        var target = _visible.FirstOrDefault(o => o != t && o.Pinned == t.Pinned && !o.Bounds.IsEmpty &&
            (Horizontal ? center >= o.Bounds.X && center < o.Bounds.Right : center >= o.Bounds.Y && center < o.Bounds.Bottom));
        if (target != null)
        {
            float moved = (Horizontal ? target.Bounds.X : target.Bounds.Y) - start;
            if (Horizontal) _pressPt.X += (int)moved; else _pressPt.Y += (int)moved;
            int ti = _tabs.IndexOf(target);
            _tabs.Remove(t);
            _tabs.Insert(Math.Min(ti, _tabs.Count), t);
            if (!t.Pinned) t.GroupId = target.GroupId;
            _active = _tabs.IndexOf(t);
            float keep = t.AnimX;
            LayoutTabs();
            t.AnimX = keep;
        }
        InvalidateTabs();
    }

    void EndTabDrag()
    {
        foreach (var t in _tabs) t.AnimX = float.NaN;
        LayoutTabs();
        InvalidateTabs();
    }

    // ------------------------------------------------------------------ grupos

    int _nextGroupId = 1;

    void AddToNewGroup(Tab t)
    {
        var used = _groups.Select(g => g.Color).ToHashSet();
        int color = Enumerable.Range(1, Theme.GroupColors.Length - 1).FirstOrDefault(c => !used.Contains(c), 1);
        var grp = new TabGroup { Id = _nextGroupId++, Name = "", Color = color };
        _groups.Add(grp);
        AddToGroup(t, grp.Id);
        RenameGroup(grp.Id);
    }

    void AddToGroup(Tab t, int gid)
    {
        if (t.Pinned) Pin(t, false);
        var act = ActiveTab ?? t;
        t.GroupId = gid;
        var last = _tabs.LastOrDefault(x => x.GroupId == gid && x != t);
        if (last != null)
        {
            _tabs.Remove(t);
            _tabs.Insert(_tabs.IndexOf(last) + 1, t);
        }
        _active = Math.Max(0, _tabs.IndexOf(act));
        CleanGroups();
        LayoutChrome(); Invalidate();
    }

    void CleanGroups() => _groups.RemoveAll(g => !_tabs.Any(t => t.GroupId == g.Id));

    void ToggleGroupCollapsed(int gid)
    {
        var g = _groups.FirstOrDefault(x => x.Id == gid);
        if (g == null) return;
        g.Collapsed = !g.Collapsed;
        LayoutChrome(); Invalidate();
    }

    void RenameGroup(int gid)
    {
        var g = _groups.FirstOrDefault(x => x.Id == gid);
        if (g == null) return;
        var anchor = _groupChips.FirstOrDefault(c => c.gid == gid).r;
        ShowInputPopup("Nombre del grupo", g.Name, anchor.IsEmpty ? _rToolbar : anchor, name => { g.Name = name.Trim(); LayoutChrome(); Invalidate(); });
    }

    void ShowGroupMenu(int gid, Point at)
    {
        var g = _groups.FirstOrDefault(x => x.Id == gid);
        if (g == null) return;
        var m = NewMenu();
        m.Items.Add(MenuItem("Cambiar nombre…", () => RenameGroup(gid)));
        var colors = MenuItem("Color", () => { });
        for (int i = 0; i < Theme.GroupColors.Length; i++)
        {
            int ci = i;
            colors.DropDownItems.Add(MenuItem((g.Color == ci ? "✓  " : "     ") + Theme.GroupColorNames[ci], () => { g.Color = ci; InvalidateTabs(); }));
        }
        m.Items.Add(colors);
        m.Items.Add(MenuItem(g.Collapsed ? "Expandir" : "Contraer", () => ToggleGroupCollapsed(gid)));
        m.Items.Add(MenuItem("Nueva pestaña en el grupo", () =>
        {
            var last = _tabs.LastOrDefault(t => t.GroupId == gid);
            NewTab(null, true, last);
        }));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Desagrupar", () => { foreach (var t in _tabs.Where(t => t.GroupId == gid)) t.GroupId = 0; CleanGroups(); LayoutChrome(); Invalidate(); }));
        m.Items.Add(MenuItem("Cerrar grupo", () =>
        {
            foreach (var t in _tabs.Where(t => t.GroupId == gid).ToList()) CloseTab(_tabs.IndexOf(t));
            CleanGroups();
        }));
        ShowMenu(m, at);
    }

    // ------------------------------------------------------------------ espacios de trabajo

    void SwitchSpace(string id)
    {
        if (id == _space || _spaces.All(s => s.Id != id)) return;
        _space = id;
        var target = _tabs.Where(t => t.SpaceId == id).OrderByDescending(t => t.LastActive).FirstOrDefault();
        if (target == null) NewTab(null, true);
        else ActivateTab(_tabs.IndexOf(target));
        UpdateSpinner();
    }

    void CycleSpace(int dir)
    {
        if (_spaces.Count < 2) return;
        int i = _spaces.FindIndex(s => s.Id == _space);
        SwitchSpace(_spaces[(i + dir + _spaces.Count) % _spaces.Count].Id);
    }

    void ShowSpacesMenu(Point at)
    {
        var m = NewMenu();
        foreach (var sp in _spaces)
        {
            var s = sp;
            var label = (s.Icon.Length > 0 ? s.Icon + "  " : "") + s.Name + (s.Profile.Length > 0 ? "   (cookies aparte)" : "");
            m.Items.Add(MenuItem((s.Id == _space ? "✓  " : "     ") + label, () => SwitchSpace(s.Id)));
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Nuevo espacio…", () => EditSpace(null)));
        m.Items.Add(MenuItem("Editar este espacio…", () => EditSpace(CurrentSpace)));
        if (_spaces.Count > 1)
            m.Items.Add(MenuItem("Eliminar este espacio", () =>
            {
                var sp = CurrentSpace;
                int n = _tabs.Count(t => t.SpaceId == sp.Id);
                if (n > 0 && MessageBox.Show(this, $"¿Eliminar «{sp.Name}» y cerrar sus {n} pestañas?", "Jet", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                var other = _spaces.First(s => s.Id != sp.Id);
                foreach (var t in _tabs.Where(t => t.SpaceId == sp.Id).ToList()) { _tabs.Remove(t); _shown.Remove(t); _readerOn.Remove(t); CloseView(t.Controller); t.Unload(); }
                CleanGroups();
                _spaces.Remove(sp);
                _active = -1;
                _space = "";
                SwitchSpace(other.Id);
            }));
        ShowMenu(m, at);
    }

    void EditSpace(Space? sp)
    {
        bool isNew = sp == null;
        var target = sp ?? new Space { Id = Guid.NewGuid().ToString("N")[..8], Name = "Espacio " + (_spaces.Count + 1), Color = _spaces.Count % Theme.GroupColors.Length + 1 };
        var p = new PopupPanel(this, new Size(S(340), S(250)));
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var name = new TextBox { Text = target.Name, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Font = _fUrl, Bounds = new Rectangle(S(18), S(56), S(220), S(28)) };
        var icon = new TextBox { Text = target.Icon, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Omnibox, ForeColor = Theme.Text, Font = _fUrl, Bounds = new Rectangle(S(250), S(56), S(72), S(28)), MaxLength = 4, PlaceholderText = "😀" };
        bool sepProfile = target.Profile.Length > 0;
        p.Controls.Add(name); p.Controls.Add(icon);
        p.FormClosed += (_, _) => fT.Dispose();
        p.PaintContent = (g, pp) =>
        {
            int pad = S(18), w = pp.ClientSize.Width;
            TextRenderer.DrawText(g, isNew ? "Nuevo espacio" : "Editar espacio", fT, new Rectangle(pad, S(14), w, S(28)), Theme.Text, TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "Nombre e icono (un emoji)", _fSmall, new Rectangle(pad, S(36), w, S(18)), Theme.TextDim, TextFormatFlags.NoPadding);
            var row = new Rectangle(S(8), S(98), w - S(16), S(52));
            if (pp.IsHover(row)) FillRound(g, row, Theme.Hover, S(8));
            TextRenderer.DrawText(g, "Cookies y sesiones aparte", _fTab, new Rectangle(pad, row.Y + S(8), w - S(90), S(20)), Theme.Text, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Otro perfil: inicia sesión con otras cuentas", _fSmall, new Rectangle(pad, row.Y + S(28), w - S(90), S(18)), Theme.TextDim, TextFormatFlags.NoPadding);
            PopupPanel.Toggle(g, new Rectangle(w - pad - S(40), row.Y + S(15), S(40), S(22)), sepProfile, isNew || target.Profile.Length == 0);
            if (isNew || target.Profile.Length == 0) pp.Clickables.Add((row, () => { sepProfile = !sepProfile; pp.Invalidate(); }));
            var ok = new Rectangle(w - pad - S(110), pp.ClientSize.Height - S(52), S(110), S(34));
            FillRound(g, ok, pp.IsHover(ok) ? ControlPaint.Light(Theme.Accent, 0.15f) : Theme.Accent, S(17));
            TextRenderer.DrawText(g, isNew ? "Crear" : "Guardar", PillFont, ok, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            pp.Clickables.Add((ok, () =>
            {
                target.Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : target.Name;
                target.Icon = icon.Text.Trim();
                if (sepProfile && target.Profile.Length == 0)
                {
                    target.Profile = "espacio-" + target.Id;
                    // Las que ya estaban abiertas pasan también al perfil nuevo (se recargan con sus cookies aparte).
                    foreach (var t in _tabs.Where(t => t.SpaceId == target.Id)) { Discard(t); t.Profile = target.Profile; }
                }
                if (isNew) _spaces.Add(target);
                pp.Close();
                if (isNew) SwitchSpace(target.Id);
                LayoutChrome(); Invalidate();
            }));
        };
        ShowPopupAt(p, _rSpaceBtn.IsEmpty ? _rMenu : _rSpaceBtn);
        name.Focus();
    }

    // ------------------------------------------------------------------ vista dividida

    int _nextSplit = 1;

    void SplitWith(Tab other)
    {
        var a = ActiveTab;
        if (a == null || other == a) return;
        if (other.Pinned) Pin(other, false);
        if (a.Pinned) Pin(a, false);
        if (a.SplitId == 0) a.SplitId = _nextSplit++;
        if (_tabs.Count(t => t.SplitId == a.SplitId) >= 4) return;
        other.SplitId = a.SplitId;
        other.SpaceId = a.SpaceId;
        // Juntas en la tira, a la derecha de la activa
        _tabs.Remove(other);
        int ai = _tabs.IndexOf(a);
        int pos = ai + 1;
        while (pos < _tabs.Count && _tabs[pos].SplitId == a.SplitId) pos++;
        _tabs.Insert(pos, other);
        _active = _tabs.IndexOf(a);
        _splitRatios.Remove(a.SplitId);
        LayoutChrome(); Invalidate();
    }

    void Unsplit(Tab t)
    {
        int sid = t.SplitId;
        if (sid == 0) return;
        t.SplitId = 0;
        var rest = _tabs.Where(x => x.SplitId == sid).ToList();
        if (rest.Count == 1) rest[0].SplitId = 0;
        _splitRatios.Remove(sid);
        LayoutChrome(); Invalidate();
    }

    void ToggleSplit()
    {
        var a = ActiveTab;
        if (a == null) return;
        if (a.SplitId != 0)
        {
            foreach (var t in _tabs.Where(t => t.SplitId == a.SplitId).ToList()) t.SplitId = 0;
            LayoutChrome(); Invalidate();
            return;
        }
        var other = _visible.Where(t => t != a && t.SplitId == 0 && !t.Pinned).OrderByDescending(t => t.LastActive).FirstOrDefault();
        if (other != null) SplitWith(other);
        else
        {
            var n = new Tab { Url = NewTabUrl, SpaceId = _space, Profile = CurrentSpace.Profile };
            _tabs.Add(n);
            SplitWith(n);
        }
    }

    void DragDivider(int i, int mouseX)
    {
        var t = ActiveTab;
        if (t == null || t.SplitId == 0 || !_splitRatios.TryGetValue(t.SplitId, out var ratios) || i + 1 >= ratios.Length) return;
        int gap = S(6);
        float usable = _rContent.Width - gap * (ratios.Length - 1);
        float leftEdge = _rContent.X + ratios.Take(i).Sum() * usable + gap * i;
        float pair = ratios[i] + ratios[i + 1];
        float newLeft = Math.Clamp((mouseX - leftEdge) / usable, 0.12f, pair - 0.12f);
        ratios[i] = newLeft;
        ratios[i + 1] = pair - newLeft;
        LayoutContent();
        Invalidate(_rContent);
    }

    // ------------------------------------------------------------------ menús

    ContextMenuStrip NewMenu() => new()
    {
        Renderer = new DarkMenuRenderer(),
        ShowImageMargin = false,
        Font = _fMenu,
        Padding = new Padding(S(4)),
    };

    ToolStripMenuItem MenuItem(string text, Action a, string keys = "", bool enabled = true)
    {
        var it = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, ForeColor = Theme.Text, Padding = new Padding(S(6), S(5), S(6), S(5)), Enabled = enabled };
        it.Click += (_, _) => a();
        it.DropDown.BackColor = Theme.Popup;
        return it;
    }

    void ShowMenu(ContextMenuStrip m, Point screen)
    {
        foreach (ToolStripItem it in m.Items) if (it is ToolStripMenuItem mi) foreach (ToolStripItem sub in mi.DropDownItems) sub.ForeColor = Theme.Text;
        var stop = WatchOutsideClicks(p => InsideMenu(m, p), () => m.Close(ToolStripDropDownCloseReason.AppClicked));
        m.Closed += (_, _) => { stop(); OverlayClosed(); BeginInvoke(m.Dispose); };
        m.Show(screen);
    }

    /// <summary>¿El punto está dentro del menú o de alguno de sus submenús abiertos?</summary>
    static bool InsideMenu(ToolStripDropDown d, Point p)
    {
        if (d.Visible && d.Bounds.Contains(p)) return true;
        foreach (ToolStripItem it in d.Items)
            if (it is ToolStripDropDownItem di && di.HasDropDownItems && di.DropDown.Visible && InsideMenu(di.DropDown, p)) return true;
        return false;
    }

    // ------------------------------------------------------------------ cerrar menús y paneles al pulsar fuera

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    static bool AnyMouseDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;

    /// <summary>
    /// Mientras hay un menú o panel abierto (y solo entonces), mira 25 veces por segundo si se ha pulsado
    /// fuera. Hace falta porque los clics dentro de la web los recibe otro proceso del motor y Windows
    /// no se los cuenta al menú. Devuelve la función para dejar de vigilar.
    /// </summary>
    Action WatchOutsideClicks(Func<Point, bool> inside, Action close)
    {
        var t = new System.Windows.Forms.Timer { Interval = 40 };
        bool wasDown = AnyMouseDown();
        t.Tick += (_, _) =>
        {
            bool down = AnyMouseDown();
            if (down && !wasDown && !inside(Cursor.Position)) close();
            wasDown = down;
        };
        t.Start();
        return () => { t.Stop(); t.Dispose(); };
    }

    long _overlayClosedAt;
    Hit _swallowClick;
    /// <summary>Un menú o panel acaba de cerrarse: si ha sido por un clic en la ventana, ese clic no hace nada más.</summary>
    void OverlayClosed() => _overlayClosedAt = Environment.TickCount64;

    void ShowTabMenu(Tab t, Point at)
    {
        var m = NewMenu();
        m.Items.Add(MenuItem("Nueva pestaña a la derecha", () => NewTab(null, true, t)));
        m.Items.Add(MenuItem("Recargar", () => t.Core?.Reload(), "Ctrl+R"));
        m.Items.Add(MenuItem("Duplicar", () => NewTab(t.Core?.Source ?? t.Url, true, t)));
        m.Items.Add(MenuItem(t.Pinned ? "Desfijar" : "Fijar", () => Pin(t, !t.Pinned)));
        if (_tabs.Count > 1 && !IsPrivate) m.Items.Add(MenuItem("Mover a una ventana nueva", () => { var u = t.Source() ?? t.Url; int i = _tabs.IndexOf(t); if (i < 0) return; CloseTab(i); if (Store.Closed.Count > 0 && Store.Closed[0].Url == u) Store.Closed.RemoveAt(0); OpenNewWindow(u); }));
        bool muted = t.Muted;
        m.Items.Add(MenuItem(muted ? "Activar sonido del sitio" : "Silenciar sitio", () =>
        {
            foreach (var x in _tabs.Where(x => x.Host == t.Host && x.Core != null)) x.Core!.IsMuted = !muted;
        }));
        m.Items.Add(new ToolStripSeparator());

        var grp = MenuItem("Añadir a un grupo", () => { });
        grp.DropDownItems.Add(MenuItem("Grupo nuevo", () => AddToNewGroup(t)));
        foreach (var g in _groups.Where(g => g.Id != t.GroupId))
        {
            int gid = g.Id;
            grp.DropDownItems.Add(MenuItem("●  " + (g.Name.Length > 0 ? g.Name : "Grupo sin nombre"), () => AddToGroup(t, gid)));
        }
        m.Items.Add(grp);
        if (t.GroupId != 0) m.Items.Add(MenuItem("Quitar del grupo", () => { t.GroupId = 0; CleanGroups(); LayoutChrome(); Invalidate(); }));

        var spaces = MenuItem("Mover a un espacio", () => { });
        foreach (var s in _spaces.Where(s => s.Id != t.SpaceId))
        {
            var sid = s.Id;
            spaces.DropDownItems.Add(MenuItem((s.Icon.Length > 0 ? s.Icon + "  " : "") + s.Name, () => MoveToSpace(t, sid)));
        }
        spaces.DropDownItems.Add(MenuItem("Espacio nuevo…", () => EditSpace(null)));
        m.Items.Add(spaces);
        if (t.SplitId != 0) m.Items.Add(MenuItem("Quitar de la vista dividida", () => Unsplit(t)));
        else if (t != ActiveTab) m.Items.Add(MenuItem("Ver junto a la pestaña actual", () => SplitWith(t)));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Cerrar", () => CloseTab(_tabs.IndexOf(t)), "Ctrl+W"));
        m.Items.Add(MenuItem("Cerrar las demás", () =>
        {
            foreach (var x in _visible.Where(x => x != t && !x.Pinned).ToList()) CloseTab(_tabs.IndexOf(x));
        }));
        m.Items.Add(MenuItem("Cerrar las de la derecha", () =>
        {
            int vi = _visible.IndexOf(t);
            foreach (var x in _visible.Skip(vi + 1).Where(x => !x.Pinned).ToList()) CloseTab(_tabs.IndexOf(x));
        }));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Reabrir pestaña cerrada", ReopenClosed, "Ctrl+Mayús+T"));
        ShowMenu(m, at);
    }

    void MoveToSpace(Tab t, string spaceId)
    {
        t.SpaceId = spaceId;
        t.GroupId = 0;
        t.SplitId = 0;
        var profile = _spaces.FirstOrDefault(s => s.Id == spaceId)?.Profile ?? "";
        if (profile != t.Profile) { Discard(t); t.Profile = profile; } // espacio con cookies aparte: se abre con las suyas
        CleanGroups();
        if (t == ActiveTab)
        {
            var next = _tabs.Where(x => x.SpaceId == _space).OrderByDescending(x => x.LastActive).FirstOrDefault();
            if (next != null) ActivateTab(_tabs.IndexOf(next)); else NewTab(null, true);
        }
        LayoutChrome(); Invalidate();
    }

    void ShowStripMenu(Point at)
    {
        var st = Store.Settings;
        var m = NewMenu();
        m.Items.Add(MenuItem("Nueva pestaña", () => NewTab(null, true), "Ctrl+T"));
        m.Items.Add(MenuItem("Reabrir pestaña cerrada", ReopenClosed, "Ctrl+Mayús+T"));
        m.Items.Add(new ToolStripSeparator());
        foreach (var (id, name) in new[] { ("arriba", "Pestañas arriba"), ("izquierda", "Pestañas a la izquierda"), ("derecha", "Pestañas a la derecha") })
            m.Items.Add(MenuItem((st.TabLayout == id ? "✓  " : "     ") + name, () => PatchSetting("tabLayout", id)));
        m.Items.Add(MenuItem((st.Compact ? "✓  " : "     ") + "Modo compacto", () => PatchSetting("compact", !st.Compact)));
        m.Items.Add(MenuItem((st.BookmarksBar == "siempre" ? "✓  " : "     ") + "Mostrar barra de marcadores", () => PatchSetting("bookmarksBar", st.BookmarksBar == "siempre" ? "nueva" : "siempre"), "Ctrl+Mayús+B"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("Personalizar la barra…", () => OpenInternal("ajustes.html#barra")));
        ShowMenu(m, at);
    }

    // ------------------------------------------------------------------ vista previa al pasar el ratón

    readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 550 };
    TabPreview? _preview;
    Tab? _previewFor;

    void OnHoverChanged(Hit h)
    {
        var t = h.Kind is HitKind.Tab or HitKind.TabAudio && h.Index >= 0 && h.Index < _tabs.Count ? _tabs[h.Index] : null;
        if (t == _previewFor) return;
        _previewFor = t;
        _previewTimer.Stop();
        if (t == null) { HideTabPreview(); return; }
        if (!Store.Settings.HoverPreview && !(VCollapsed && !Horizontal) && !t.Pinned) { HideTabPreview(); return; }
        if (_preview is { Visible: true }) ShowTabPreview(); // ya visible: cambia al momento
        else
        {
            if (_previewTimer.Tag == null) { _previewTimer.Tag = 1; _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); ShowTabPreview(); }; }
            _previewTimer.Start();
        }
    }

    void ShowTabPreview()
    {
        var t = _previewFor;
        if (t == null || t.Bounds.IsEmpty || _draggingTab) return;
        _preview ??= new TabPreview(this);
        var r = Rectangle.Round(t.Bounds);
        var screen = RectangleToScreen(r);
        Point at = Horizontal ? new Point(screen.X, screen.Bottom + S(6))
            : Store.Settings.TabLayout == "derecha" ? new Point(screen.X - S(270), screen.Y) : new Point(screen.Right + S(8), screen.Y);
        _preview.ShowFor(t, Store.Settings.HoverPreview ? t.Thumb : null, at);
    }

    void HideTabPreview()
    {
        _previewTimer.Stop();
        _previewFor = null;
        _preview?.Hide();
    }

    /// <summary>
    /// Miniatura para la vista previa: una sola captura por página, 1,5 s después de cargar y solo si
    /// sigue a la vista (reducida a 240 px: ~150 KB por pestaña). Nada si la opción está apagada.
    /// </summary>
    async void CaptureThumb(Tab t)
    {
        if (!Store.Settings.HoverPreview || t.Core == null || t.IsNewTab || t.IsInternal) return;
        var src = t.Core.Source;
        await Task.Delay(1500);
        if (IsDisposed || t.Core == null || t.Core.Source != src || !_shown.Contains(t) || t.Controller?.IsVisible != true || WindowState == FormWindowState.Minimized) return;
        try
        {
            using var ms = new MemoryStream();
            await t.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, ms);
            ms.Position = 0;
            using var full = Image.FromStream(ms);
            int w = S(240), h = Math.Max(1, full.Height * w / Math.Max(1, full.Width));
            h = Math.Min(h, S(150));
            var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(full, new Rectangle(0, 0, w, h), new Rectangle(0, 0, full.Width, full.Width * h / w), GraphicsUnit.Pixel);
            }
            t.Thumb?.Dispose();
            t.Thumb = bmp;
        }
        catch { }
    }

    // ------------------------------------------------------------------ reposo, cierre automático y límite de RAM

    async void SleepIdleTabs()
    {
        var st = Store.Settings;
        var now = DateTime.UtcNow;
        var sleep = st.SleepMinutes > 0 ? TimeSpan.FromMinutes(st.SleepMinutes) : TimeSpan.MaxValue;
        var discard = st.DiscardMinutes > 0 ? TimeSpan.FromMinutes(st.DiscardMinutes) : TimeSpan.MaxValue;

        // Cierre automático de pestañas olvidadas (quedan en "Cerradas recientemente").
        if (st.AutoCloseDays > 0)
        {
            var limit = now - TimeSpan.FromDays(st.AutoCloseDays);
            foreach (var t in _tabs.Where(t => !t.Pinned && !_shown.Contains(t) && !t.Audible && t.LastActive < limit && !t.IsNewTab).ToList())
                if (_tabs.Count > 1) CloseTab(_tabs.IndexOf(t));
        }

        foreach (var t in _tabs.ToArray())
        {
            if (_shown.Contains(t) || t.Core == null || t.Audible || t.HiddenSince == DateTime.MaxValue) continue;
            if (st.NeverSleep.Contains(Adblock.SiteOf(t.Host))) continue;
            var idle = now - t.HiddenSince;
            if (idle > discard) Discard(t);
            else if (idle > sleep && !t.Suspended)
            {
                try { var ok = await t.Core.TrySuspendAsync(); t.Suspended = ok && !_shown.Contains(t); } catch { }
            }
        }
        if (st.RamLimitMb > 0) EnforceRamLimit(st.RamLimitMb);
        SleepPanels();
    }

    void Discard(Tab t)
    {
        if (t.Core == null) return;
        t.Url = t.Source() ?? t.Url;
        _shown.Remove(t);
        _readerOn.Remove(t);
        CloseView(t.Controller);
        t.Unload();
    }

    /// <summary>Limitador de RAM (aproximado): duerme y luego descarga las pestañas ocultas más antiguas.</summary>
    void EnforceRamLimit(int limitMb)
    {
        if (_env == null) return;
        long total = 0;
        try
        {
            foreach (var info in _env.GetProcessInfos())
            {
                try { using var p = System.Diagnostics.Process.GetProcessById(info.ProcessId); total += p.PrivateMemorySize64; } catch { }
            }
            total += Environment.WorkingSet;
        }
        catch { return; }
        if (total / (1024 * 1024) <= limitMb) return;
        var victim = _tabs.Where(t => !_shown.Contains(t) && t.Core != null && !t.Audible).OrderBy(t => t.HiddenSince).FirstOrDefault();
        if (victim == null) return;
        if (!victim.Suspended) _ = victim.Core!.TrySuspendAsync().ContinueWith(r => victim.Suspended = r.Status == TaskStatus.RanToCompletion && r.Result, TaskScheduler.FromCurrentSynchronizationContext());
        else Discard(victim);
    }

    // ------------------------------------------------------------------ sesión

    void RestoreSession(Session s)
    {
        if (s.Spaces.Count > 0) { _spaces.Clear(); _spaces.AddRange(s.Spaces); }
        _groups.AddRange(s.Groups);
        _nextGroupId = _groups.Count > 0 ? _groups.Max(g => g.Id) + 1 : 1;
        foreach (var st in s.Tabs)
        {
            var space = _spaces.Any(x => x.Id == st.Space) ? st.Space : _spaces[0].Id;
            var t = new Tab
            {
                Url = st.Url.Replace("https://pluma.local/", "https://jet.local/"), // sesiones de cuando se llamaba Pluma
                Title = string.IsNullOrEmpty(st.Title) ? st.Url : st.Title, Pinned = st.Pinned, GroupId = st.Group,
                SpaceId = space, OpenerId = st.Opener, SplitId = st.Split,
                LastActive = st.LastActive > 0 ? DateTimeOffset.FromUnixTimeSeconds(st.LastActive).UtcDateTime : DateTime.UtcNow,
                Profile = _spaces.First(x => x.Id == space).Profile,
            };
            if (st.Id > 0) { t.Id = st.Id; Tab.EnsureIdAbove(st.Id); }
            _tabs.Add(t);
        }
        foreach (var (k, v) in s.SplitRatios) _splitRatios[k] = v;
        _nextSplit = _tabs.Count > 0 ? _tabs.Max(t => t.SplitId) + 1 : 1;
        _space = _spaces.Any(x => x.Id == s.ActiveSpace) ? s.ActiveSpace : _spaces[0].Id;
        _active = Math.Clamp(s.Active, 0, _tabs.Count - 1);
        if (_tabs.Count > 0 && _tabs[_active].SpaceId != _space) _space = _tabs[_active].SpaceId;
        CleanGroups();
    }

    Session BuildSession()
    {
        var b = _fullscreen ? _preFullscreenBounds : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var s = new Session
        {
            Active = Math.Max(0, _active), Groups = [.. _groups], Spaces = [.. _spaces], ActiveSpace = _space,
            Window = [b.X, b.Y, b.Width, b.Height],
            Maximized = (_fullscreen ? _preFullscreenState : WindowState) == FormWindowState.Maximized || (WindowState == FormWindowState.Minimized && _wasMaximized),
        };
        if (!Store.Settings.RestoreSession) return s; // sin recordar pestañas: solo el sitio de la ventana
        foreach (var t in _tabs)
            s.Tabs.Add(new SessionTab
            {
                Url = t.IsNewTab ? NewTabUrl : t.Source() is { Length: > 0 } src && src != "about:blank" ? src : t.Url, Title = t.Title, Id = t.Id, Pinned = t.Pinned, Group = t.GroupId, Space = t.SpaceId,
                Opener = t.OpenerId, Split = t.SplitId, LastActive = new DateTimeOffset(t.LastActive).ToUnixTimeSeconds(),
            });
        foreach (var (k, v) in _splitRatios) if (_tabs.Any(t => t.SplitId == k)) s.SplitRatios[k] = v;
        return s;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason == CloseReason.WindowsShutDown) { Updater.Postpone = true; SaveSessions(); _quitting = true; Store.FlushAll(); return; } // Windows se apaga: sin preguntas
        if (!_quitting && !_exitCleared && !ConfirmDownloads([this])) { e.Cancel = true; return; }
        if (!IsPrivate && !_exitCleared) SaveSessions(closing: this);
        // "Borrar al salir": se espera a que el motor borre (máx. 4 s) con la ventana ya oculta.
        if (NeedsExitClear && Windows.Count(w => !w.IsPrivate) == 1)
        {
            e.Cancel = true;
            Hide();
            ClearOnExitThenClose();
            return;
        }
        Store.SaveSettingsSoon();
        Store.Flush();
        _glance?.Close();
        foreach (var t in _tabs) { t.Controller?.Close(); t.Controller = null; t.Core = null; }
        foreach (var c in _downloadViews) c.Close();
        _downloadViews.Clear();
        foreach (var pnl in _panelViews.Values) pnl.ctl?.Close();
    }
}

/// <summary>Tarjeta de vista previa de una pestaña (título, sitio y miniatura). No roba el foco.</summary>
sealed class TabPreview : Form
{
    readonly MainForm _owner;
    Tab? _tab;
    Bitmap? _thumb;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public TabPreview(MainForm owner)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; cp.ClassStyle |= 0x20000; return cp; } // NOACTIVATE | TOOLWINDOW, sombra
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int border = ColorTranslator.ToWin32(Theme.PopupBorder); DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }

    public void ShowFor(Tab t, Bitmap? thumb, Point at)
    {
        _tab = t; _thumb = thumb;
        int w = _owner.S(256);
        int h = _owner.S(58) + (thumb != null ? thumb.Height + _owner.S(8) : 0);
        var wa = Screen.FromPoint(at).WorkingArea;
        Bounds = new Rectangle(Math.Min(at.X, wa.Right - w - 4), Math.Min(at.Y, wa.Bottom - h - 4), w, h);
        BackColor = Theme.Popup;
        Invalidate();
        if (!Visible) Show(_owner);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Popup);
        if (_tab == null) return;
        int pad = _owner.S(12), w = ClientSize.Width;
        using var fT = new Font(Font.FontFamily, _owner.S(13), FontStyle.Bold, GraphicsUnit.Pixel);
        using var fS = new Font(Font.FontFamily, _owner.S(12), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, _tab.Title, fT, new Rectangle(pad, _owner.S(10), w - pad * 2, _owner.S(20)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        var host = _tab.IsNewTab ? "Nueva pestaña" : _tab.Host.StartsWith("www.") ? _tab.Host[4..] : _tab.Host;
        var extra = _tab.Suspended ? " · en reposo" : _tab.Core == null && !_tab.IsNewTab ? " · descargada (ahorra memoria)" : "";
        TextRenderer.DrawText(g, host + extra, fS, new Rectangle(pad, _owner.S(32), w - pad * 2, _owner.S(18)), Theme.TextDim, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        if (_thumb != null)
        {
            var r = new Rectangle((w - _thumb.Width) / 2, _owner.S(58), _thumb.Width, _thumb.Height);
            g.DrawImage(_thumb, r);
        }
    }
}
