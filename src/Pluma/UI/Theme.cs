using System.Globalization;
using System.Text;
using Pluma.Core;

namespace Pluma.UI;

/// <summary>
/// Colores de la interfaz. Se derivan de 5 colores base (marco, barra, omnibox, fondo, texto) + acento,
/// así cualquier tema (predefinido, personalizado, mod o el color de la web) queda coherente.
/// </summary>
static class Theme
{
    public static Color Frame, Toolbar, TabActive, TabHover, Omnibox, OmniboxHover, Accent, Text, TextDim, Icon,
        IconDisabled, Separator, Hover, Pressed, Popup, PopupBorder, Content, ToggleOff, Line;
    public static readonly Color Shield = Color.FromArgb(255, 112, 67);
    public static readonly Color ShieldOff = Color.FromArgb(128, 131, 140);
    public static readonly Color CloseHover = Color.FromArgb(196, 43, 28);
    public static bool IsDark = true;

    /// <summary>Colores de grupo de pestañas (como Chrome): gris, azul, rojo, amarillo, verde, rosa, morado, cian, naranja.</summary>
    public static readonly Color[] GroupColors =
    [
        Color.FromArgb(154, 160, 166), Color.FromArgb(138, 180, 248), Color.FromArgb(242, 139, 130), Color.FromArgb(253, 214, 99),
        Color.FromArgb(129, 201, 149), Color.FromArgb(255, 139, 203), Color.FromArgb(197, 138, 249), Color.FromArgb(120, 217, 236),
        Color.FromArgb(252, 173, 112),
    ];
    public static readonly string[] GroupColorNames = ["Gris", "Azul", "Rojo", "Amarillo", "Verde", "Rosa", "Morado", "Cian", "Naranja"];

    public sealed record Preset(string Id, string Name, string Frame, string Toolbar, string Omnibox, string Content, string Text);

    public static readonly Preset[] Presets =
    [
        new("oscuro", "Oscuro", "#18191d", "#28292e", "#191a1e", "#18191d", "#eceef2"),
        new("claro", "Claro", "#dfe1e5", "#ffffff", "#eef0f3", "#ffffff", "#1f2024"),
        new("medianoche", "Medianoche", "#000000", "#0d0d10", "#17171b", "#000000", "#e9e9ec"),
        new("grafito", "Grafito", "#262626", "#353535", "#212121", "#1e1e1e", "#ededed"),
        new("nord", "Nord", "#2e3440", "#3b4252", "#2b303b", "#2e3440", "#eceff4"),
        new("rosa", "Rosa", "#2a1d25", "#3a2833", "#281c23", "#231920", "#f6e8ef"),
        new("bosque", "Bosque", "#18211d", "#24302a", "#17201c", "#141c18", "#e4eee8"),
    ];

    // Último estado aplicado (para no repintar si nada cambia).
    static string _key = "";

    /// <summary>Recalcula la paleta. <paramref name="tint"/> = color de la web activa (si está activado).</summary>
    public static bool Apply(Color? tint = null)
    {
        var s = Store.Settings;
        var id = s.Theme == "sistema" ? (WindowsUsesLight() ? "claro" : "oscuro") : s.Theme;
        string frame, toolbar, omni, content, text;
        if (id == "personalizado" && s.CustomTheme.Count > 0)
        {
            var d = Presets[0];
            frame = s.CustomTheme.GetValueOrDefault("frame", d.Frame);
            toolbar = s.CustomTheme.GetValueOrDefault("toolbar", d.Toolbar);
            omni = s.CustomTheme.GetValueOrDefault("omnibox", d.Omnibox);
            content = s.CustomTheme.GetValueOrDefault("content", d.Content);
            text = s.CustomTheme.GetValueOrDefault("text", d.Text);
        }
        else
        {
            var p = Presets.FirstOrDefault(x => x.Id == id) ?? Presets[0];
            (frame, toolbar, omni, content, text) = (p.Frame, p.Toolbar, p.Omnibox, p.Content, p.Text);
        }
        var key = $"{frame}{toolbar}{omni}{content}{text}{s.Accent}{tint?.ToArgb()}";
        if (key == _key) return false;
        _key = key;

        var cFrame = Parse(frame, Color.Black);
        var cToolbar = Parse(toolbar, Color.Black);
        var cOmni = Parse(omni, Color.Black);
        var cText = Parse(text, Color.White);
        Content = Parse(content, cFrame);
        Accent = Parse(s.Accent, Color.FromArgb(118, 126, 255));

        if (tint is { } t)
        {
            // Color de la web: la barra toma su color; el texto se elige por contraste.
            bool light = Luma(t) > 0.55;
            cToolbar = t;
            cFrame = Mix(t, light ? Color.Black : Color.Black, light ? 0.10 : 0.28);
            cOmni = Mix(t, light ? Color.White : Color.Black, light ? 0.55 : 0.30);
            cText = light ? Color.FromArgb(28, 29, 33) : Color.FromArgb(240, 241, 244);
        }

        Frame = cFrame;
        Toolbar = TabActive = cToolbar;
        Omnibox = cOmni;
        Text = cText;
        IsDark = Luma(cToolbar) < 0.5;
        TabHover = Mix(cFrame, cToolbar, 0.5);
        OmniboxHover = Mix(cOmni, cText, 0.035);
        TextDim = Mix(cText, cToolbar, 0.38);
        Icon = Mix(cText, cToolbar, 0.10);
        IconDisabled = Mix(cText, cToolbar, 0.62);
        Separator = Mix(cText, cFrame, 0.84);
        Line = Mix(cFrame, Color.Black, IsDark ? 0.35 : 0.10);
        Hover = IsDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0);
        Pressed = IsDark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0);
        Popup = IsDark ? Mix(cToolbar, Color.White, 0.035) : Color.White;
        PopupBorder = Mix(cText, Popup, 0.82);
        ToggleOff = Mix(cText, Popup, 0.68);
        return true;
    }

    public static void Invalidate() => _key = "";

    static bool WindowsUsesLight()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    public static Color Parse(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
        return h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, null, out var v)
            ? Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255) : fallback;
    }

    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

    public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>Variables CSS para las páginas internas (ajustes, historial…).</summary>
    public static string CssVarsJson()
    {
        var bg = Mix(Content, Frame, 0.0);
        var surface = IsDark ? Mix(Content, Color.White, 0.055) : Mix(Content, Color.Black, 0.035);
        var surface2 = IsDark ? Mix(Content, Color.White, 0.09) : Mix(Content, Color.Black, 0.06);
        var sb = new StringBuilder("{");
        void V(string k, string v) { if (sb.Length > 1) sb.Append(','); sb.Append('"').Append(k).Append("\":\"").Append(v).Append('"'); }
        V("--bg", Hex(bg)); V("--surface", Hex(surface)); V("--surface-2", Hex(surface2));
        V("--text", Hex(Text)); V("--dim", Hex(TextDim)); V("--accent", Hex(Accent));
        V("--border", Hex(PopupBorder)); V("--hover", IsDark ? "rgba(255,255,255,.07)" : "rgba(0,0,0,.05)");
        V("--danger", IsDark ? "#ff6b6b" : "#d93025"); V("--radius", Store.Settings.Radius + "px");
        var font = string.IsNullOrWhiteSpace(Store.Settings.UiFont) ? "\\\"Segoe UI Variable Text\\\",\\\"Segoe UI\\\",system-ui,sans-serif"
            : "\\\"" + Store.Settings.UiFont.Replace("\"", "") + "\\\",\\\"Segoe UI\\\",system-ui,sans-serif";
        V("--font", font);
        sb.Append('}');
        return "{\"dark\":" + (IsDark ? "true" : "false") + ",\"vars\":" + sb + "}";
    }

    public static string PresetsJson()
    {
        var sb = new StringBuilder("[");
        foreach (var p in Presets)
        {
            if (sb.Length > 1) sb.Append(',');
            sb.Append($"{{\"id\":\"{p.Id}\",\"name\":\"{p.Name}\",\"colors\":{{\"frame\":\"{p.Frame}\",\"toolbar\":\"{p.Toolbar}\",\"accent\":\"{Store.Settings.Accent}\",\"text\":\"{p.Text}\"}}}}");
        }
        sb.Append(",{\"id\":\"sistema\",\"name\":\"Según Windows\",\"colors\":{\"frame\":\"#dfe1e5\",\"toolbar\":\"#28292e\",\"accent\":\"" + Store.Settings.Accent + "\",\"text\":\"#eceef2\"}}");
        sb.Append(",{\"id\":\"personalizado\",\"name\":\"Personalizado\",\"colors\":{\"frame\":\"" + Store.Settings.CustomTheme.GetValueOrDefault("frame", "#18191d") +
                  "\",\"toolbar\":\"" + Store.Settings.CustomTheme.GetValueOrDefault("toolbar", "#28292e") + "\",\"accent\":\"" + Store.Settings.Accent +
                  "\",\"text\":\"" + Store.Settings.CustomTheme.GetValueOrDefault("text", "#eceef2") + "\"}}");
        return sb.Append(']').ToString();
    }
}
