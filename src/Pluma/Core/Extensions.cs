using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pluma.Core;

/// <summary>
/// Extensiones de la Chrome Web Store: descarga del paquete CRX3 oficial, verificación de su
/// firma, descompresión y lectura del manifiesto. La carga en el motor la hace la interfaz
/// (CoreWebView2Profile.AddBrowserExtensionAsync) con la carpeta que devuelve esto.
/// </summary>
public static partial class Extensions
{
    /// <summary>Paquete descargado y verificado, listo para confirmar e instalar.</summary>
    public sealed class Package
    {
        public required string Id { get; init; }
        public required string Folder { get; init; }   // carpeta temporal descomprimida
        public required string Name { get; init; }
        public required string Version { get; init; }
        public required List<string> Warnings { get; init; }
    }

    /// <summary>Lo que la interfaz necesita de una extensión instalada.</summary>
    public sealed class Info
    {
        public required string Id { get; init; }
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string? Popup { get; set; }      // ruta relativa de la ventana de la acción
        public string? Options { get; set; }    // ruta relativa de la página de opciones
        public string? IconFile { get; set; }   // ruta absoluta del icono
        public string Title { get; set; } = "";
        public bool Enabled { get; set; } = true;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    // chromewebstore.google.com/detail/<nombre>/<id>  y el formato antiguo chrome.google.com/webstore/detail/...
    [GeneratedRegex(@"^https://(?:chromewebstore\.google\.com/detail/(?:[^/?#]+/)?|chrome\.google\.com/webstore/detail/(?:[^/?#]+/)?)([a-p]{32})(?:[/?#]|$)")]
    private static partial Regex StoreUrlRx();

    /// <summary>Id de la extensión si la URL es su ficha en la Chrome Web Store.</summary>
    public static string? StoreIdFrom(string? url) => url != null && StoreUrlRx().Match(url) is { Success: true } m ? m.Groups[1].Value : null;

    public static string FolderOf(string id) => Path.Combine(Paths.Extensions, id);

    // ------------------------------------------------------------------ descarga

    static string CrxUrl(string id, string chromeVersion) =>
        $"https://clients2.google.com/service/update2/crx?response=redirect&prodversion={ProdVersion(chromeVersion)}" +
        $"&acceptformat=crx3&x=id%3D{id}%26installsource%3Dondemand%26uc";

    static string ProdVersion(string v)
    {
        // "143.0.3650.75" (o "143.0.3650.75 canary"): la tienda solo necesita la versión numérica.
        var m = Regex.Match(v, @"\d+(\.\d+){1,3}");
        return m.Success ? m.Value : "140.0.0.0";
    }

    /// <summary>Descarga, verifica y descomprime en una carpeta temporal. Lanza si algo no cuadra.</summary>
    public static async Task<Package> DownloadAsync(string id, string chromeVersion, string? url = null)
    {
        var crx = await Http.GetByteArrayAsync(url ?? CrxUrl(id, chromeVersion));
        var (zip, publicKey) = VerifyCrx3(crx, id);

        var tmp = Path.Combine(Paths.Extensions, ".tmp-" + id + "-" + Environment.TickCount64);
        Directory.CreateDirectory(tmp);
        try
        {
            using (var ms = new MemoryStream(zip))
            using (var za = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                var root = Path.GetFullPath(tmp) + Path.DirectorySeparatorChar;
                foreach (var entry in za.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(tmp, entry.FullName));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // sin rutas fuera de la carpeta
                    if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
            }

            // "key" en el manifiesto = la clave pública del paquete: así el motor le da el mismo id
            // que en Chrome (sus datos, inicios de sesión y enlaces internos dependen de ello).
            var manifestPath = Path.Combine(tmp, "manifest.json");
            var manifest = ReadManifest(manifestPath) ?? throw new InvalidDataException("El paquete no tiene manifest.json válido.");
            manifest["key"] = Convert.ToBase64String(publicKey);
            File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            return new Package
            {
                Id = id,
                Folder = tmp,
                Name = Localize(tmp, manifest, manifest["name"]?.GetValue<string>() ?? id),
                Version = manifest["version"]?.GetValue<string>() ?? "",
                Warnings = PermissionWarnings(manifest),
            };
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>Pasa la carpeta temporal a su sitio definitivo y devuelve la ruta para el motor.</summary>
    public static string Commit(Package p)
    {
        var dest = FolderOf(p.Id);
        if (Directory.Exists(dest))
        {
            // Actualización: se sustituyen los archivos manteniendo la misma carpeta (los datos
            // de la extensión viven en el perfil, no aquí).
            var old = dest + ".old-" + Environment.TickCount64;
            Directory.Move(dest, old);
            TryDelete(old);
        }
        Directory.Move(p.Folder, dest);
        return dest;
    }

    public static void Discard(Package p) => TryDelete(p.Folder);

    public static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    /// <summary>Limpia restos de instalaciones interrumpidas.</summary>
    public static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(Paths.Extensions)) return;
            foreach (var d in Directory.GetDirectories(Paths.Extensions))
            {
                var n = Path.GetFileName(d);
                if (n.StartsWith(".tmp-", StringComparison.Ordinal) || n.Contains(".old-")) TryDelete(d);
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------ CRX3

    /// <summary>
    /// Formato CRX3: "Cr24", versión 3, longitud de cabecera, cabecera protobuf y el zip.
    /// Se comprueba que la clave cuyo hash da el id firma el contenido (RSA-SHA256).
    /// </summary>
    static (byte[] zip, byte[] publicKey) VerifyCrx3(byte[] crx, string expectedId)
    {
        if (crx.Length < 12 || crx[0] != 'C' || crx[1] != 'r' || crx[2] != '2' || crx[3] != '4')
            throw new InvalidDataException("La descarga no es un paquete de extensión (CRX).");
        if (BitConverter.ToUInt32(crx, 4) != 3) throw new InvalidDataException("Versión de CRX no soportada.");
        int headerLen = checked((int)BitConverter.ToUInt32(crx, 8));
        if (12 + headerLen > crx.Length) throw new InvalidDataException("CRX truncado.");
        var header = crx.AsSpan(12, headerLen);
        var zip = crx.AsSpan(12 + headerLen).ToArray();

        var proofs = new List<(byte[] key, byte[] sig)>();
        byte[]? signedHeaderData = null;
        foreach (var (field, data) in Protobuf(header.ToArray()))
        {
            if (field == 2) // sha256_with_rsa: AsymmetricKeyProof { public_key = 1; signature = 2; }
            {
                byte[]? k = null, s = null;
                foreach (var (f2, d2) in Protobuf(data.ToArray())) { if (f2 == 1) k = d2.ToArray(); else if (f2 == 2) s = d2.ToArray(); }
                if (k != null && s != null) proofs.Add((k, s));
            }
            else if (field == 10000) signedHeaderData = data.ToArray();
        }
        if (signedHeaderData == null) throw new InvalidDataException("CRX sin datos firmados.");
        byte[]? crxId = null;
        foreach (var (f, d) in Protobuf(signedHeaderData)) if (f == 1) crxId = d.ToArray();
        if (crxId == null || IdFromBytes(crxId) != expectedId) throw new InvalidDataException("El paquete no corresponde a esta extensión.");

        // Mensaje firmado: "CRX3 SignedData\0" + longitud (LE32) + signed_header_data + zip
        var prefix = Encoding.ASCII.GetBytes("CRX3 SignedData\0");
        var msg = new byte[prefix.Length + 4 + signedHeaderData.Length + zip.Length];
        prefix.CopyTo(msg, 0);
        BitConverter.GetBytes((uint)signedHeaderData.Length).CopyTo(msg, prefix.Length);
        signedHeaderData.CopyTo(msg, prefix.Length + 4);
        zip.CopyTo(msg, prefix.Length + 4 + signedHeaderData.Length);

        foreach (var (key, sig) in proofs)
        {
            if (IdFromBytes(SHA256.HashData(key).AsSpan(0, 16)) != expectedId) continue;
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(key, out _);
            if (!rsa.VerifyData(msg, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw new InvalidDataException("La firma del paquete no es válida.");
            return (zip, key);
        }
        throw new InvalidDataException("El paquete no está firmado por esta extensión.");
    }

    static string IdFromBytes(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(32);
        foreach (var x in b) { sb.Append((char)('a' + (x >> 4))); sb.Append((char)('a' + (x & 15))); }
        return sb.ToString();
    }

    /// <summary>Lector mínimo de protobuf: solo campos de longitud delimitada (lo que usa CRX3).</summary>
    static List<(int field, ReadOnlyMemory<byte> data)> Protobuf(byte[] buf)
    {
        var list = new List<(int, ReadOnlyMemory<byte>)>();
        int i = 0;
        ulong Varint()
        {
            ulong v = 0; int shift = 0;
            while (true)
            {
                if (i >= buf.Length) throw new InvalidDataException("Cabecera CRX dañada.");
                byte b = buf[i++];
                v |= (ulong)(b & 0x7f) << shift;
                if ((b & 0x80) == 0) return v;
                shift += 7;
                if (shift > 63) throw new InvalidDataException("Cabecera CRX dañada.");
            }
        }
        while (i < buf.Length)
        {
            var tag = Varint();
            int field = (int)(tag >> 3), wire = (int)(tag & 7);
            switch (wire)
            {
                case 0: Varint(); break;
                case 1: i += 8; break;
                case 5: i += 4; break;
                case 2:
                    {
                        int len = checked((int)Varint());
                        if (i + len > buf.Length) throw new InvalidDataException("Cabecera CRX dañada.");
                        list.Add((field, new ReadOnlyMemory<byte>(buf, i, len)));
                        i += len;
                        break;
                    }
                default: throw new InvalidDataException("Cabecera CRX dañada.");
            }
        }
        return list;
    }

    // ------------------------------------------------------------------ manifiesto

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static JsonObject? ReadManifest(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            if (text.Length > 0 && text[0] == '﻿') text = text[1..];
            return JsonNode.Parse(text, documentOptions: Lenient) as JsonObject;
        }
        catch { return null; }
    }

    /// <summary>Lee lo que la interfaz necesita de una extensión instalada en su carpeta.</summary>
    public static Info? Read(string id, string engineName)
    {
        var dir = FolderOf(id);
        var m = ReadManifest(Path.Combine(dir, "manifest.json"));
        if (m == null) return null;
        var action = (m["action"] ?? m["browser_action"] ?? m["page_action"]) as JsonObject;
        var info = new Info
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(engineName) ? Localize(dir, m, m["name"]?.GetValue<string>() ?? id) : engineName,
            Version = m["version"]?.GetValue<string>() ?? "",
            Popup = Str(action?["default_popup"]),
            Options = Str((m["options_ui"] as JsonObject)?["page"]) ?? Str(m["options_page"]),
        };
        info.Title = Localize(dir, m, Str(action?["default_title"]) ?? info.Name);
        info.IconFile = BestIcon(dir, action?["default_icon"]) ?? BestIcon(dir, m["icons"]);
        return info;
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s.TrimStart('/') : null;

    static string? BestIcon(string dir, JsonNode? icons)
    {
        string? rel = null;
        if (icons is JsonValue) rel = Str(icons);
        else if (icons is JsonObject o)
        {
            // El más cercano a 32 px por arriba (se ve nítido a cualquier escala habitual).
            int best = int.MaxValue;
            foreach (var (k, v) in o)
            {
                if (!int.TryParse(k, out var size) || Str(v) is not { } p) continue;
                int score = size >= 32 ? size - 32 : 1000 + (32 - size);
                if (score < best) { best = score; rel = p; }
            }
        }
        if (rel == null) return null;
        var full = Path.GetFullPath(Path.Combine(dir, rel));
        return full.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
    }

    /// <summary>Resuelve "__MSG_clave__" con _locales (español si existe; si no, el idioma por defecto).</summary>
    static string Localize(string dir, JsonObject m, string text)
    {
        var match = Regex.Match(text, "^__MSG_(\\w+)__$");
        if (!match.Success) return text;
        var key = match.Groups[1].Value;
        var locales = new List<string> { "es", "es_419" };
        if (Str(m["default_locale"]) is { } def) locales.Add(def);
        locales.Add("en");
        foreach (var loc in locales)
        {
            var file = Path.Combine(dir, "_locales", loc, "messages.json");
            if (!File.Exists(file)) continue;
            if (ReadManifest(file) is not { } msgs) continue;
            foreach (var (k, v) in msgs)
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase) && Str((v as JsonObject)?["message"]) is { } s)
                    return s;
        }
        return text;
    }

    /// <summary>Avisos de permisos, como los que enseña Chrome al instalar.</summary>
    static List<string> PermissionWarnings(JsonObject m)
    {
        var perms = new HashSet<string>(StringComparer.Ordinal);
        void Add(JsonNode? arr) { if (arr is JsonArray a) foreach (var x in a) if (Str(x) is { } s) perms.Add(s); }
        Add(m["permissions"]); Add(m["host_permissions"]);
        if (m["content_scripts"] is JsonArray cs)
            foreach (var c in cs) Add((c as JsonObject)?["matches"]);

        var w = new List<string>();
        bool allSites = perms.Any(p => p is "<all_urls>" or "*://*/*" or "http://*/*" or "https://*/*" or "*://*/");
        if (allSites) w.Add("Leer y cambiar todos tus datos en todos los sitios web");
        else
        {
            var hosts = perms.Where(p => p.Contains("://")).Select(p => p.Split("://", 2)[1].Split('/')[0].TrimStart('*', '.')).Distinct().Take(4).ToList();
            if (hosts.Count > 0) w.Add("Leer y cambiar tus datos en " + string.Join(", ", hosts));
        }
        if (perms.Contains("history") || perms.Contains("tabs") || perms.Contains("webNavigation")) w.Add("Leer tu historial de navegación");
        if (perms.Contains("clipboardRead")) w.Add("Leer los datos que copias y pegas");
        if (perms.Contains("clipboardWrite")) w.Add("Modificar los datos que copias y pegas");
        if (perms.Contains("notifications")) w.Add("Mostrar notificaciones");
        if (perms.Contains("nativeMessaging")) w.Add("Comunicarse con aplicaciones instaladas en el equipo");
        if (perms.Contains("downloads")) w.Add("Gestionar tus descargas");
        if (perms.Contains("privacy")) w.Add("Cambiar ajustes de privacidad");
        if (perms.Contains("management")) w.Add("Gestionar tus otras extensiones");
        return w;
    }

    // ------------------------------------------------------------------ actualizaciones

    /// <summary>Pregunta a la tienda si hay versión nueva. Devuelve la URL del paquete o null.</summary>
    public static async Task<string?> CheckUpdateAsync(string id, string currentVersion, string chromeVersion)
    {
        var url = $"https://clients2.google.com/service/update2/crx?prodversion={ProdVersion(chromeVersion)}&acceptformat=crx3" +
                  $"&x=id%3D{id}%26v%3D{Uri.EscapeDataString(currentVersion)}%26uc";
        var xml = await Http.GetStringAsync(url);
        var tag = Regex.Match(xml, "<updatecheck\\b[^>]*>");
        if (!tag.Success) return null;
        string? Attr(string name) => Regex.Match(tag.Value, name + "=\"([^\"]+)\"") is { Success: true } a ? a.Groups[1].Value : null;
        var codebase = Attr("codebase");
        var newVersion = Attr("version");
        if (codebase == null || newVersion == null) return null;
        return IsNewer(newVersion, currentVersion) ? System.Net.WebUtility.HtmlDecode(codebase) : null;
    }

    static bool IsNewer(string a, string b)
    {
        var pa = a.Split('.'); var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length && int.TryParse(pa[i], out var xa) ? xa : 0;
            int y = i < pb.Length && int.TryParse(pb[i], out var yb) ? yb : 0;
            if (x != y) return x > y;
        }
        return false;
    }
}
