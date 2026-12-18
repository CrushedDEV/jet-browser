using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pluma.Core;

/// <summary>
/// Mods: paquetes JSON que cambian el aspecto y los ajustes de Jet y añaden estilos a webs.
/// Formato: {"id","name","version","description","theme":{frame,toolbar,omnibox,content,text,accent},
/// "settings":{...ajustes...},"styles":{"sitio.com":"css"}}. Al desactivarlo se restauran los ajustes
/// que tenía el usuario antes. Sin código: un mod no puede ejecutar nada.
/// </summary>
public static partial class Mods
{
    public sealed class Mod
    {
        public string Id = "", Name = "", Version = "", Description = "";
        public bool Enabled;
        public JsonObject? Theme, Settings;
        public Dictionary<string, string> Styles = [];
    }

    static string Dir => Path.Combine(Paths.Root, "mods");
    static List<Mod>? _mods;
    public static List<Mod> All => _mods ??= Load();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,40}$")] private static partial Regex IdRx();

    static List<Mod> Load()
    {
        var list = new List<Mod>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var f in Directory.GetFiles(Dir, "*.json").Where(f => !f.EndsWith(".antes.json")))
        {
            try { if (Parse(File.ReadAllText(f)) is { } m) list.Add(m); } catch { }
        }
        return list;
    }

    static Mod? Parse(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject o) return null;
        var id = o["id"]?.GetValue<string>()?.Trim().ToLowerInvariant() ?? "";
        if (!IdRx().IsMatch(id)) throw new InvalidDataException("El mod necesita un \"id\" (letras, números y guiones).");
        var m = new Mod
        {
            Id = id,
            Name = o["name"]?.GetValue<string>() ?? id,
            Version = o["version"]?.GetValue<string>() ?? "",
            Description = o["description"]?.GetValue<string>() ?? "",
            Enabled = o["enabled"]?.GetValue<bool>() ?? false,
            Theme = o["theme"] as JsonObject,
            Settings = o["settings"] as JsonObject,
        };
        if (o["styles"] is JsonObject st)
            foreach (var (site, css) in st)
                if (css is JsonValue v && v.TryGetValue<string>(out var s)) m.Styles[site.ToLowerInvariant()] = s;
        return m;
    }

    static void Save(Mod m)
    {
        Directory.CreateDirectory(Dir);
        var o = new JsonObject
        {
            ["id"] = m.Id, ["name"] = m.Name, ["version"] = m.Version, ["description"] = m.Description, ["enabled"] = m.Enabled,
            ["theme"] = m.Theme?.DeepClone(), ["settings"] = m.Settings?.DeepClone(),
            ["styles"] = new JsonObject(m.Styles.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        };
        File.WriteAllText(Path.Combine(Dir, m.Id + ".json"), o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public static Mod Install(string json)
    {
        var m = Parse(json) ?? throw new InvalidDataException("No es un mod válido.");
        m.Enabled = false;
        All.RemoveAll(x => x.Id == m.Id);
        All.Add(m);
        Save(m);
        return m;
    }

    public static void Remove(string id)
    {
        var m = All.FirstOrDefault(x => x.Id == id);
        if (m == null) return;
        if (m.Enabled) Toggle(id, false);
        All.Remove(m);
        try { File.Delete(Path.Combine(Dir, id + ".json")); } catch { }
    }

    /// <summary>Activa o desactiva. Al activar guarda los ajustes que va a tocar para poder volver.</summary>
    public static void Toggle(string id, bool on)
    {
        var m = All.FirstOrDefault(x => x.Id == id);
        if (m == null || m.Enabled == on) return;
        var backupPath = Path.Combine(Dir, id + ".antes.json");
        var current = JsonNode.Parse(Store.SettingsJson())!.AsObject();
        if (on)
        {
            var patch = new JsonObject();
            if (m.Theme != null)
            {
                var custom = new JsonObject();
                foreach (var k in new[] { "frame", "toolbar", "omnibox", "content", "text" })
                    if (m.Theme[k] is JsonNode v) custom[k] = v.DeepClone();
                if (custom.Count > 0) { patch["theme"] = "personalizado"; patch["customTheme"] = custom; }
                if (m.Theme["accent"] is JsonNode acc) patch["accent"] = acc.DeepClone();
            }
            if (m.Settings != null) foreach (var (k, v) in m.Settings) patch[k] = v?.DeepClone();
            var backup = new JsonObject();
            foreach (var (k, _) in patch) backup[k] = current[k]?.DeepClone();
            File.WriteAllText(backupPath, backup.ToJsonString());
            Store.PatchSettings(patch);
        }
        else if (File.Exists(backupPath))
        {
            if (JsonNode.Parse(File.ReadAllText(backupPath)) is JsonObject backup) Store.PatchSettings(backup);
            File.Delete(backupPath);
        }
        m.Enabled = on;
        Save(m);
    }

    /// <summary>CSS de los mods activos para un sitio (se suma al estilo propio del usuario).</summary>
    public static string CssFor(string site)
    {
        if (_mods == null && !Directory.Exists(Dir)) return "";
        var parts = All.Where(m => m.Enabled).Select(m => m.Styles.GetValueOrDefault(site) ?? m.Styles.GetValueOrDefault("*")).Where(s => !string.IsNullOrEmpty(s));
        return string.Join("\n", parts);
    }
}
