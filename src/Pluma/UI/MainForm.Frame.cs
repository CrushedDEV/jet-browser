using Pluma.Core;
using System.Runtime.InteropServices;

namespace Pluma.UI;

/// <summary>Marco de ventana propio: sin barra de título de Windows, pero con
/// redimensionado nativo, sombra, esquinas redondeadas y Snap Layouts de Windows 11.</summary>
partial class MainForm
{
    const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1,
        WM_NCLBUTTONUP = 0xA2, WM_NCLBUTTONDBLCLK = 0xA3, WM_NCMOUSELEAVE = 0x2A2, WM_MOVE = 0x3, WM_ACTIVATE = 0x6,
        WM_SETTINGCHANGE = 0x1A, WM_NCRBUTTONUP = 0xA5;
    const int HTCLIENT = 1, HTCAPTION = 2, HTMAXBUTTON = 9, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
    const int WS_CLIPCHILDREN = 0x02000000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public nint hwndTrack; public uint dwHoverTime; }
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }

    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS m);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] static extern nint MonitorFromRect(ref RECT r, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(nint mon, ref MONITORINFO mi);
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    bool _maxBtnNcHover, _maxBtnNcPressed, _ncTracking;
    bool _fullscreen;
    FormWindowState _preFullscreenState;
    Rectangle _preFullscreenBounds;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= WS_CLIPCHILDREN;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        DwmSetWindowAttribute(Handle, 20, ref on, 4);           // DWMWA_USE_IMMERSIVE_DARK_MODE
        int round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4);        // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
        int border = ColorTranslator.ToWin32(Theme.Frame);
        DwmSetWindowAttribute(Handle, 34, ref border, 4);       // DWMWA_BORDER_COLOR
        var m = new MARGINS { T = 1 };
        DwmExtendFrameIntoClientArea(Handle, ref m);            // conserva la sombra nativa
    }

    bool IsMaximized => WindowState == FormWindowState.Maximized;

    int FrameX => GetSystemMetricsForDpi(32, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi);
    int FrameY => GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi);

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCCALCSIZE when m.WParam != 0:
                {
                    // El área cliente ocupa todo excepto los bordes laterales/inferior invisibles
                    // (que Windows sigue usando para redimensionar).
                    var r = Marshal.PtrToStructure<RECT>(m.LParam);
                    if (_fullscreen) { /* todo es cliente */ }
                    else if (IsZoomed(Handle))
                    {
                        // Maximizada: Windows coloca la ventana un borde más allá de la pantalla por cada lado.
                        // Se pregunta a Windows (WindowState aún no está al día en este momento) y el área
                        // cliente se ajusta exactamente al área útil del monitor (sin tapar la barra de tareas).
                        var mon = MonitorFromRect(ref r, 2);
                        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                        if (mon != 0 && GetMonitorInfo(mon, ref mi)) r = mi.rcWork;
                        else { r.Left += FrameX; r.Right -= FrameX; r.Top += FrameY; r.Bottom -= FrameY; }
                    }
                    else
                    {
                        r.Left += FrameX; r.Right -= FrameX; r.Bottom -= FrameY;
                    }
                    Marshal.StructureToPtr(r, m.LParam, false);
                    m.Result = 0;
                    return;
                }
            case WM_NCHITTEST:
                {
                    base.WndProc(ref m);
                    if (m.Result != HTCLIENT || _fullscreen) return;
                    var pt = PointToClient(new Point((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF)));
                    if (!IsZoomed(Handle) && pt.Y < S(5))
                    {
                        m.Result = pt.X < S(12) ? HTTOPLEFT : pt.X > ClientSize.Width - S(12) ? HTTOPRIGHT : HTTOP;
                        return;
                    }
                    var hit = HitTest(pt);
                    m.Result = hit.Kind switch
                    {
                        HitKind.Max => HTMAXBUTTON,
                        HitKind.Caption => HTCAPTION,
                        _ => HTCLIENT,
                    };
                    return;
                }
            case WM_NCMOUSEMOVE:
                {
                    bool over = m.WParam == HTMAXBUTTON;
                    if (over != _maxBtnNcHover) { _maxBtnNcHover = over; InvalidateChrome(); }
                    if (over && !_ncTracking)
                    {
                        var t = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 0x10 | 0x2, hwndTrack = Handle };
                        TrackMouseEvent(ref t);
                        _ncTracking = true;
                    }
                    if (over && _hover.Kind != HitKind.None) { _hover = default; }
                    break;
                }
            case WM_NCMOUSELEAVE:
                _ncTracking = false;
                if (_maxBtnNcHover || _maxBtnNcPressed) { _maxBtnNcHover = _maxBtnNcPressed = false; InvalidateChrome(); }
                break;
            case WM_NCLBUTTONDOWN when m.WParam == HTMAXBUTTON:
                _maxBtnNcPressed = true; InvalidateChrome();
                m.Result = 0;
                return;
            case WM_NCLBUTTONDBLCLK when m.WParam == HTMAXBUTTON:
                m.Result = 0;
                return;
            case WM_NCLBUTTONUP when m.WParam == HTMAXBUTTON:
                if (_maxBtnNcPressed) ToggleMaximize();
                _maxBtnNcPressed = false; InvalidateChrome();
                m.Result = 0;
                return;
            case WM_NCRBUTTONUP when m.WParam == HTCAPTION:
                // Botón derecho en el hueco de la tira: el menú de Jet (el del sistema sigue en Alt+Espacio).
                m.Result = 0;
                var at = new Point((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF));
                BeginInvoke(() => ShowStripMenu(at));
                return;
            case WM_SETTINGCHANGE:
                base.WndProc(ref m);
                // Cambio de tema claro/oscuro o de fondo de pantalla en Windows.
                _wallpaperDirty = true;
                if (Store.Settings.Theme == "sistema" || Store.Settings.Mica) BeginInvoke(() => ApplySettings());
                return;
            case WM_MOVE:
                base.WndProc(ref m);
                foreach (var t in _shown) t.Controller?.NotifyParentWindowPositionChanged();
                if (_openPanel != null && _panelViews.TryGetValue(_openPanel.Url, out var pv)) pv.ctl?.NotifyParentWindowPositionChanged();
                _glance?.Reposition();
                if (Store.Settings.Mica) InvalidateChrome(); // el fondo depende de dónde está la ventana
                return;
        }
        base.WndProc(ref m);
    }

    void ToggleMaximize() => WindowState = IsMaximized ? FormWindowState.Normal : FormWindowState.Maximized;

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        if (on)
        {
            _preFullscreenState = WindowState;
            _preFullscreenBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _fullscreen = true;
            if (IsMaximized) WindowState = FormWindowState.Normal;
            Bounds = Screen.FromHandle(Handle).Bounds;
        }
        else
        {
            _fullscreen = false;
            Bounds = _preFullscreenBounds;
            WindowState = _preFullscreenState;
        }
        LayoutChrome();
        Invalidate();
    }
}
