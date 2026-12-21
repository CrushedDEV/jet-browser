using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pluma.Core;

/// <summary>
/// Actualización automática desde las releases de GitHub. La versión nueva se descarga en segundo plano, se
/// comprueba su huella SHA-256 y se deja preparada junto al programa; se instala al cerrar Jet (o al volver a
/// abrirlo, si se cerró de golpe). Windows deja renombrar un programa en marcha, así que no hace falta instalador.
/// </summary>
public static partial class Updater
{
    public const string RepoUrl = "https://github.com/CrushedDEV/jet-browser";
    const long MaxZip = 200L * 1024 * 1024;

    static string Dir => Path.Combine(Paths.AppDir, ".actualizacion");
    static string ReadyDir => Path.Combine(Dir, "lista");
    static string OldDir => Path.Combine(Dir, "anterior");
    static string Exe => Path.Combine(Paths.AppDir, "Jet.exe");

    /// <summary>Windows se está apagando: se instalará al volver a abrir Jet.</summary>
    public static bool Postpone { get; set; }
    /// <summary>Tras instalar, abrir Jet otra vez.</summary>
    public static bool Restart { get; set; }

    public static Version Current { get; } = Norm(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0));
    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    public static string Show(Version v) => $"{v.Major}.{v.Minor}" + (v.Build > 0 ? "." + v.Build : "");

    /// <summary>Las compilaciones propias llevan símbolos (Jet.pdb) y no se reemplazan solas; las publicadas, no los llevan.</summary>
    static bool OwnBuild => File.Exists(Path.Combine(Paths.AppDir, "Jet.pdb"));

    /// <summary>Versión descargada y pendiente de instalar.</summary>
    public static Version? Ready
    {
        get
        {
            var dll = Path.Combine(ReadyDir, "Jet.dll");
            if (!File.Exists(dll)) return null;
            return Version.TryParse(FileVersionInfo.GetVersionInfo(dll).FileVersion, out var v) && Norm(v) > Current ? Norm(v) : null;
        }
    }

    public sealed record Result(bool Newer, string Latest, bool Ready);

    // Solo para probar en local: con el registro de pruebas activo y una dirección de este mismo equipo.
    static readonly string? TestApi = Program.Tracing && Environment.GetEnvironmentVariable("PLUMA_UPDATE_URL") is { } u
        && u.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) ? u : null;

    [GeneratedRegex(@"^Jet-[\d.]+\.zip$")] private static partial Regex ZipRx();
    static readonly SemaphoreSlim _busy = new(1, 1);

    /// <summary>Mira la última release y, si es más nueva, la deja preparada para instalarse.</summary>
    public static async Task<Result> CheckAsync()
    {
        await _busy.WaitAsync();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Jet/" + Show(Current));
            using var res = await http.GetAsync(TestApi ?? "https://api.github.com/repos/CrushedDEV/jet-browser/releases/latest");
            if (res.StatusCode == HttpStatusCode.NotFound) return new(false, "", false); // aún no hay ninguna
            res.EnsureSuccessStatusCode();
            var rel = JsonNode.Parse(await res.Content.ReadAsStringAsync());
            if (!Version.TryParse((rel?["tag_name"]?.GetValue<string>() ?? "").TrimStart('v', 'V'), out var tag)) return new(false, "", false);
            var latest = Norm(tag);
            if (latest <= Current) return new(false, Show(latest), false);
            if (Ready == latest) return new(true, Show(latest), true);
            if (OwnBuild) return new(true, Show(latest), false);

            var asset = (rel!["assets"] as JsonArray)?.FirstOrDefault(a => ZipRx().IsMatch(a?["name"]?.GetValue<string>() ?? ""));
            var url = asset?["browser_download_url"]?.GetValue<string>() ?? "";
            var digest = asset?["digest"]?.GetValue<string>() ?? "";
            bool trusted = url.StartsWith(RepoUrl + "/releases/download/", StringComparison.Ordinal) || (TestApi != null && url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal));
            if (!trusted || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return new(true, Show(latest), false); // sin huella no se instala sola
            try { await PrepareAsync(http, url, digest[7..], latest); }
            catch (Exception ex) { Program.LogError(ex); return new(true, Show(latest), false); } // carpeta protegida, disco lleno…: queda la descarga a mano
            return new(true, Show(latest), true);
        }
        finally { _busy.Release(); }
    }

    static async Task PrepareAsync(HttpClient http, string url, string sha, Version expected)
    {
        Directory.CreateDirectory(Dir);
        File.SetAttributes(Dir, FileAttributes.Directory | FileAttributes.Hidden);
        var zip = Path.Combine(Dir, "descarga.zip");
        var tmp = Path.Combine(Dir, "nueva");
        try
        {
            using (var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                res.EnsureSuccessStatusCode();
                if (res.Content.Headers.ContentLength > MaxZip) throw new InvalidDataException("Actualización demasiado grande.");
                await using var from = await res.Content.ReadAsStreamAsync();
                await using var to = File.Create(zip);
                await from.CopyToAsync(to);
            }
            await Task.Run(() =>
            {
                string got;
                using (var s = File.OpenRead(zip)) got = Convert.ToHexString(SHA256.HashData(s));
                if (!got.Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("La actualización descargada no coincide con su huella.");
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                ZipFile.ExtractToDirectory(zip, tmp);
                var v = FileVersionInfo.GetVersionInfo(Path.Combine(tmp, "Jet.dll")).FileVersion;
                if (!File.Exists(Path.Combine(tmp, "Jet.exe")) || !Version.TryParse(v, out var ver) || Norm(ver) != expected)
                    throw new InvalidDataException("La actualización no contiene la versión esperada de Jet.");
                // Si pide otra versión de .NET podría no abrirse en este equipo: esa se instala a mano.
                if (Runtime(tmp) != Runtime(Paths.AppDir)) throw new InvalidDataException("La versión nueva necesita otro .NET.");
                if (Directory.Exists(ReadyDir)) Directory.Delete(ReadyDir, true);
                Directory.Move(tmp, ReadyDir); // a partir de aquí está completa
            });
        }
        finally { try { File.Delete(zip); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
    }

    static string Runtime(string dir) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "Jet.runtimeconfig.json")))?["runtimeOptions"]?["tfm"]?.GetValue<string>() ?? "";

    /// <summary>
    /// Cambia los archivos por los nuevos. Los de antes se apartan primero: si algo falla, vuelven a su sitio.
    /// True si se ha instalado.
    /// </summary>
    public static bool Install()
    {
        if (Postpone || !Directory.Exists(ReadyDir)) return false;
        var moved = new List<(string from, string to)>();
        try
        {
            if (Ready == null) { Directory.Delete(ReadyDir, true); return false; } // ya instalada
            var aside = Path.Combine(OldDir, Guid.NewGuid().ToString("N")[..8]);
            foreach (var src in Directory.GetFiles(ReadyDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(ReadyDir, src);
                var dest = Path.Combine(Paths.AppDir, rel);
                if (File.Exists(dest))
                {
                    var old = Path.Combine(aside, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
                    File.Move(dest, old);
                    moved.Add((dest, old));
                }
                else Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Move(src, dest);
                moved.Add((src, dest));
            }
            Directory.Delete(ReadyDir, true);
            return true;
        }
        catch (Exception ex)
        {
            Program.LogError(ex);
            for (int i = moved.Count - 1; i >= 0; i--)
                try { File.Move(moved[i].to, moved[i].from); } catch (Exception e2) { Program.LogError(e2); }
            return false;
        }
    }

    public static void Launch(string? url = null)
    {
        var psi = new ProcessStartInfo(Exe) { UseShellExecute = false };
        if (url != null) psi.ArgumentList.Add(url);
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Borra los archivos de la versión anterior (en su momento estaban en uso).</summary>
    public static void Clean()
    {
        try
        {
            if (Directory.Exists(OldDir)) Directory.Delete(OldDir, true);
            if (Directory.Exists(Dir) && !Directory.EnumerateFileSystemEntries(Dir).Any()) Directory.Delete(Dir);
        }
        catch { } // aún en uso: la próxima vez
    }
}
