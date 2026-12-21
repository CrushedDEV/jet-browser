using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pluma.Core;

/// <summary>
/// Sincronización sin servidor: una carpeta que ya sincroniza el usuario (OneDrive, Google Drive,
/// Dropbox…). Jet guarda ahí marcadores, notas, ajustes y reglas, y los mezcla entre equipos.
/// Por cada archivo recuerda qué versión se sincronizó por última vez: si solo cambió un lado, gana
/// ese lado; si cambiaron los dos, mezcla (marcadores y notas sin perder nada; ajustes: el más nuevo).
/// </summary>
public static class Sync
{
    static readonly string[] MachineKeys =
    [
        "totalBlocked", "filtersUpdated", "extUpdated", "perfHwDecode", "perfHwDecodeEngine", "syncFolder", "ntpImage", "extUnpinned",
        "importRepaired", "welcomeDone", "updateChecked",
    ];

    /// <summary>Marcadores, notas y ajustes viven en el hilo de la interfaz: se leen y cambian siempre en él.</summary>
    public static SynchronizationContext? Ui { get; set; }
    static T OnUi<T>(Func<T> f)
    {
        if (Ui == null || SynchronizationContext.Current == Ui) return f();
        T result = default!; Exception? error = null;
        Ui.Send(_ => { try { result = f(); } catch (Exception ex) { error = ex; } }, null);
        return error == null ? result : throw new InvalidOperationException(error.Message, error);
    }

    static string StatePath => Paths.File("sync.json");
    public static DateTime LastRun { get; private set; }
    static readonly SemaphoreSlim _gate = new(1, 1);

    public static string? Folder => string.IsNullOrWhiteSpace(Store.Settings.SyncFolder) ? null : Path.Combine(Store.Settings.SyncFolder, "Jet");

    /// <summary>Devuelve un resumen ("2 cambios recibidos, 1 enviado") o lanza si la carpeta no vale.</summary>
    public static async Task<string> RunAsync()
    {
        var dir = Folder ?? throw new InvalidOperationException("Elige antes una carpeta de sincronización.");
        await _gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(dir);
            var state = File.Exists(StatePath) ? JsonNode.Parse(File.ReadAllText(StatePath))?.AsObject() ?? [] : [];
            int pulled = 0, pushed = 0;
            foreach (var name in new[] { "marcadores.json", "notas.json", "ajustes.json", "reglas.txt" })
            {
                var local = OnUi(() => ReadLocal(name));
                var remotePath = Path.Combine(dir, name);
                var remote = File.Exists(remotePath) ? await File.ReadAllBytesAsync(remotePath) : null;
                string lh = Hash(local), rh = remote == null ? "" : Hash(remote), last = state[name]?.GetValue<string>() ?? "";
                if (lh == rh) { state[name] = lh; continue; }
                if (remote == null || rh == last) { await File.WriteAllBytesAsync(remotePath, local); state[name] = lh; pushed++; continue; }
                if (lh == last || local.Length == 0) { OnUi(() => { ApplyLocal(name, remote); return true; }); state[name] = rh; pulled++; continue; }
                // Cambios en los dos equipos: mezcla.
                var merged = Merge(name, local, remote);
                OnUi(() => { ApplyLocal(name, merged); return true; });
                await File.WriteAllBytesAsync(remotePath, merged);
                state[name] = Hash(merged);
                pulled++; pushed++;
            }
            File.WriteAllText(StatePath, state.ToJsonString());
            LastRun = DateTime.Now;
            return pulled + pushed == 0 ? "Todo estaba al día." : $"{pulled} cambio(s) recibidos, {pushed} enviado(s).";
        }
        finally { _gate.Release(); }
    }

    static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b))[..16];

    static byte[] ReadLocal(string name) => name switch
    {
        "marcadores.json" => JsonSerializer.SerializeToUtf8Bytes(Store.Bookmarks, StoreJson.Default.BookmarkNode),
        "notas.json" => JsonSerializer.SerializeToUtf8Bytes(Store.Notes, StoreJson.Default.ListNote),
        "ajustes.json" => Encoding.UTF8.GetBytes(SharedSettings()),
        "reglas.txt" => File.Exists(Adblock.RulesPath) ? File.ReadAllBytes(Adblock.RulesPath) : [],
        _ => [],
    };

    static string SharedSettings()
    {
        var o = JsonNode.Parse(Store.SettingsJson())!.AsObject();
        foreach (var k in MachineKeys) o.Remove(k);
        return o.ToJsonString();
    }

    static void ApplyLocal(string name, byte[] data)
    {
        switch (name)
        {
            case "marcadores.json":
                if (JsonSerializer.Deserialize(data, StoreJson.Default.BookmarkNode) is { } root) Store.SetBookmarks(root);
                break;
            case "notas.json":
                if (JsonSerializer.Deserialize(data, StoreJson.Default.ListNote) is { } notes) Store.SaveNotes(notes);
                break;
            case "ajustes.json":
                if (JsonNode.Parse(data) is JsonObject o) { foreach (var k in MachineKeys) o.Remove(k); Store.PatchSettings(o); }
                break;
            case "reglas.txt":
                File.WriteAllBytes(Adblock.RulesPath, data);
                Adblock.LoadUserRules();
                break;
        }
    }

    static byte[] Merge(string name, byte[] local, byte[] remote)
    {
        switch (name)
        {
            case "marcadores.json":
                {
                    // Base: la versión remota; se añaden los enlaces locales que no estén (por URL) en una carpeta aparte.
                    var r = JsonSerializer.Deserialize(remote, StoreJson.Default.BookmarkNode)!;
                    var l = JsonSerializer.Deserialize(local, StoreJson.Default.BookmarkNode)!;
                    var urls = Store.AllLinks(r).Select(x => x.Url).ToHashSet();
                    var missing = Store.AllLinks(l).Where(x => !urls.Contains(x.Url)).ToList();
                    if (missing.Count > 0)
                    {
                        var otros = r.Children?.FirstOrDefault(c => c.Id == "otros");
                        otros?.Children?.Add(new BookmarkNode { Id = Guid.NewGuid().ToString("N")[..12], Type = "folder", Title = "De " + Environment.MachineName, Children = missing });
                    }
                    return JsonSerializer.SerializeToUtf8Bytes(r, StoreJson.Default.BookmarkNode);
                }
            case "notas.json":
                {
                    var all = (JsonSerializer.Deserialize(remote, StoreJson.Default.ListNote) ?? [])
                        .Concat(JsonSerializer.Deserialize(local, StoreJson.Default.ListNote) ?? [])
                        .GroupBy(n => n.Id).Select(g => g.OrderByDescending(n => n.Updated).First())
                        .OrderByDescending(n => n.Updated).ToList();
                    return JsonSerializer.SerializeToUtf8Bytes(all, StoreJson.Default.ListNote);
                }
            case "reglas.txt":
                {
                    var lines = Encoding.UTF8.GetString(remote).Split('\n').Concat(Encoding.UTF8.GetString(local).Split('\n'))
                        .Select(s => s.TrimEnd('\r')).Where(s => s.Length > 0).Distinct();
                    return Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n");
                }
            default:
                return remote; // ajustes: los del otro equipo (más recientes en la carpeta)
        }
    }
}
