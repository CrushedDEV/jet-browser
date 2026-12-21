using Pluma.Browser;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Pluma.Core;

namespace Pluma.UI;

[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(bool))]
internal partial class PerfJson : JsonSerializerContext;

/// <summary>Modo ligero: ajustes de rendimiento para webs pesadas (YouTube, Twitch) y generales.</summary>
partial class MainForm
{
    const string ReducedMotionOn = "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}";
    const string ReducedMotionOff = "{\"features\":[]}";

    /// <summary>"Reducir animaciones": las webs reciben prefers-reduced-motion, como si lo pidiera Windows.</summary>
    void SyncReducedMotion(Tab tab, bool isWeb)
    {
        bool want = Store.Settings.PerfReduceMotion && isWeb;
        if (tab.Core == null || tab.ReducedMotion == want) return;
        tab.ReducedMotion = want;
        ApplyReducedMotion(tab.Core, want);
    }

    static async void ApplyReducedMotion(CoreWebView2 core, bool on)
    {
        try { await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", on ? ReducedMotionOn : ReducedMotionOff); }
        catch { }
    }

    // ------------------------------------------------------------------ códecs por hardware

    bool _probing;

    /// <summary>
    /// Pregunta una vez al motor qué códecs decodifica la tarjeta gráfica de este equipo
    /// (mediaCapabilities.powerEfficient). Se repite si cambia la versión del motor.
    /// </summary>
    async void MaybeProbeDecoders(CoreWebView2 core)
    {
        var engine = _env?.BrowserVersionString ?? "";
        var st = Store.Settings;
        if (_probing || (st.PerfHwDecode.Length > 0 && st.PerfHwDecodeEngine == engine)) return;
        // En YouTube el propio modo ligero altera la respuesta: se pregunta desde cualquier otra página.
        if (Uri.TryCreate(core.Source, UriKind.Absolute, out var u) && u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) return;
        _probing = true;
        try
        {
            const string js = """
                (async () => {
                  const mc = navigator.mediaCapabilities; if (!mc) return '';
                  const q = async (t) => { try { const r = await mc.decodingInfo({ type: 'media-source',
                    video: { contentType: t, width: 1920, height: 1080, bitrate: 6000000, framerate: 30 } });
                    return r.supported && r.powerEfficient ? 1 : 0; } catch (e) { return 0; } };
                  return 'av1=' + await q('video/mp4; codecs="av01.0.08M.08"') +
                         ';vp9=' + await q('video/webm; codecs="vp09.00.40.08"') +
                         ';h264=' + await q('video/mp4; codecs="avc1.640028"');
                })()
                """;
            var args = JsonSerializer.Serialize(new Dictionary<string, object> { ["expression"] = js, ["awaitPromise"] = true, ["returnByValue"] = true }, PerfJson.Default.DictionaryStringObject);
            var res = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            using var doc = JsonDocument.Parse(res);
            var value = doc.RootElement.GetProperty("result").TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";
            if (value.StartsWith("av1=", StringComparison.Ordinal))
            {
                Store.Settings.PerfHwDecode = value; // no "st": los ajustes han podido cambiar durante la espera
                Store.Settings.PerfHwDecodeEngine = engine;
                Store.SaveSettingsSoon();
                Program.Trace("decodificación por hardware: " + value);
                foreach (var t in _tabs) t.SiteScriptHost = ""; // las próximas cargas usan el resultado
            }
        }
        catch (Exception ex) { Program.Trace("detección de códecs: " + ex.Message); }
        finally { _probing = false; }
    }

    bool HwDecodes(string codec) =>
        Store.Settings.PerfHwDecode.Split(';').Any(p => p == codec + "=1");

    /// <summary>Códecs que YouTube no debe usar en este equipo (expresión para el script de página).</summary>
    string BlockedCodecs()
    {
        var st = Store.Settings;
        if (st.PerfHwDecode.Length == 0) return "av0?1"; // aún sin detectar: AV1 es el que menos gráficas decodifican
        var block = new List<string>();
        if (!HwDecodes("av1")) block.Add("av0?1");
        if (!HwDecodes("vp9") && HwDecodes("h264")) block.Add("vp0?9");
        return string.Join("|", block);
    }

    string DecodeSummary()
    {
        if (Store.Settings.PerfHwDecode.Length == 0) return "Evita códecs que tu gráfica no decodifica";
        string M(string c, string name) => name + (HwDecodes(c) ? " ✓" : " ✗");
        return "Tu gráfica: " + M("h264", "H.264") + " · " + M("vp9", "VP9") + " · " + M("av1", "AV1");
    }

    void ShowPerfPanel()
    {
        var fT = new Font(_fUrl.FontFamily, Sf(15), FontStyle.Bold, GraphicsUnit.Pixel);
        var fS = new Font(_fUrl.FontFamily, Sf(13), GraphicsUnit.Pixel);
        var fXs = new Font(_fUrl.FontFamily, Sf(11.5f), GraphicsUnit.Pixel);
        var p = new PopupPanel(this, new Size(S(380), S(362)));
        p.FormClosed += (_, _) => { fT.Dispose(); fS.Dispose(); fXs.Dispose(); };
        p.PaintContent = (g, pp) =>
        {
            var st = Store.Settings;
            int pad = S(18), w = pp.ClientSize.Width;
            TextRenderer.DrawText(g, "Rendimiento", fT, new Rectangle(pad, S(12), w - pad * 2, S(30)), Theme.Text, TextFormatFlags.VerticalCenter);

            // Fila de dos líneas con interruptor (o un valor a la derecha).
            void Row(int y, string title, string sub, Action<Rectangle> right, Action click)
            {
                var row = new Rectangle(S(8), y, w - S(16), S(56));
                if (pp.IsHover(row)) FillRound(g, row, Theme.Hover, S(8));
                int textW = w - pad * 2 - S(84);
                TextRenderer.DrawText(g, title, fS, new Rectangle(pad, y + S(8), textW, S(20)), Theme.Text,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, sub, fXs, new Rectangle(pad, y + S(29), textW, S(20)), Theme.TextDim,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                right(new Rectangle(w - pad - S(76), y, S(76), S(56)));
                pp.Clickables.Add((row, click));
            }
            void Switch(Rectangle r, bool on) => PopupPanel.Toggle(g, new Rectangle(r.Right - S(40), r.Y + S(17), S(40), S(22)), on);

            Row(S(50), "Vídeo eficiente en YouTube", DecodeSummary(),
                r => Switch(r, st.PerfCodec), () => SetPerf(() => st.PerfCodec = !st.PerfCodec, reload: true));
            Row(S(108), "Sin vídeos que se reproducen solos", "Vistas previas, luz ambiental, portada de Twitch",
                r => Switch(r, st.PerfNoAutoplay), () => SetPerf(() => st.PerfNoAutoplay = !st.PerfNoAutoplay, reload: true));
            Row(S(166), "Calidad máxima en YouTube", "Menos resolución, menos CPU y datos",
                r => TextRenderer.DrawText(g, st.PerfYtQuality == 0 ? "Auto" : st.PerfYtQuality + "p", fS, r, Theme.Accent,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding),
                () => SetPerf(() => st.PerfYtQuality = st.PerfYtQuality switch { 0 => 1080, 1080 => 720, 720 => 480, _ => 0 }, reload: true));
            Row(S(224), "Reducir animaciones", "Pide a las webs menos movimiento",
                r => Switch(r, st.PerfReduceMotion), () =>
                {
                    SetPerf(() => st.PerfReduceMotion = !st.PerfReduceMotion, reload: false);
                    foreach (var t in _tabs) SyncReducedMotion(t, !t.IsInternal);
                });

            using (var sp = new Pen(Theme.PopupBorder)) g.DrawLine(sp, pad, S(290), w - pad, S(290));
            TextRenderer.DrawText(g, "Siempre activo: pestañas en reposo a los 5 min y nada se dibuja con la ventana minimizada. Los cambios de vídeo se aplican al recargar la página.",
                fXs, new Rectangle(pad, S(298), w - pad * 2, S(48)), Theme.TextDim, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        };
        ShowPopupAt(p, _rMenu);
    }

    void SetPerf(Action change, bool reload)
    {
        change();
        Store.SaveSettingsSoon();
        if (!reload) return;
        // La próxima carga de cada pestaña ya lleva los ajustes nuevos.
        foreach (var t in _tabs)
        {
            t.SiteScriptHost = "";
            if (t.Core != null && t.Source() is { } src && Uri.TryCreate(src, UriKind.Absolute, out var u)) _ = RegisterSiteScript(t, src, u.Host);
        }
    }
}
