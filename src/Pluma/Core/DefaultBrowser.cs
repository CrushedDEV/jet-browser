using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Pluma.Core;

/// <summary>
/// Registro de Jet como navegador en Windows (solo para el usuario actual, sin permisos de administrador).
/// Windows 10/11 no deja que un programa se haga predeterminado solo: se registra y se abre la página
/// de Configuración de Jet, donde el usuario lo confirma.
/// </summary>
public static class DefaultBrowser
{
    const string ProgId = "JetHTML";
    const string ClientKey = @"Software\Clients\StartMenuInternet\Jet";
    static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Jet.exe");

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    public static bool IsDefault()
    {
        try
        {
            foreach (var scheme in new[] { "https", "http" })
            {
                using var k = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{scheme}\UserChoice");
                if (!string.Equals(k?.GetValue("ProgId") as string, ProgId, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    public static void Register()
    {
        var exe = Exe;
        var open = $"\"{exe}\" \"%1\"";
        using (var c = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            c.SetValue("", "Documento web de Jet");
            c.SetValue("URL Protocol", "");
            c.SetValue("FriendlyTypeName", "Documento web de Jet");
            using (var i = c.CreateSubKey("DefaultIcon")) i.SetValue("", $"\"{exe}\",0");
            using (var a = c.CreateSubKey(@"Application")) { a.SetValue("ApplicationName", "Jet"); a.SetValue("ApplicationIcon", $"\"{exe}\",0"); a.SetValue("ApplicationCompany", "Jet"); }
            using var cmd = c.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", open);
        }
        using (var app = Registry.CurrentUser.CreateSubKey(ClientKey))
        {
            app.SetValue("", "Jet");
            using (var i = app.CreateSubKey("DefaultIcon")) i.SetValue("", $"\"{exe}\",0");
            using (var cmd = app.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{exe}\"");
            using var cap = app.CreateSubKey("Capabilities");
            cap.SetValue("ApplicationName", "Jet");
            cap.SetValue("ApplicationDescription", "Navegador rápido y ligero, sin anuncios.");
            cap.SetValue("ApplicationIcon", $"\"{exe}\",0");
            using (var u = cap.CreateSubKey("URLAssociations")) { u.SetValue("http", ProgId); u.SetValue("https", ProgId); }
            using (var f = cap.CreateSubKey("FileAssociations")) foreach (var ext in new[] { ".htm", ".html", ".xhtml", ".svg", ".webp", ".pdf" }) f.SetValue(ext, ProgId);
            using var sm = cap.CreateSubKey("StartMenu");
            sm.SetValue("StartMenuInternet", "Jet");
        }
        using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            reg.SetValue("Jet", ClientKey + @"\Capabilities");
        SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
    }

    public static void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Jet") { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
    }
}

/// <summary>
/// Una sola instancia por carpeta de datos: si Jet ya está abierto, un segundo arranque (un enlace
/// desde otra app, o doble clic en el icono) le pasa la dirección por una tubería con nombre y termina.
/// La espera es asíncrona: no ocupa ningún hilo mientras nadie llama.
/// </summary>
public static class SingleInstance
{
    static string PipeName
    {
        get
        {
            var h = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Paths.Root.ToLowerInvariant())))[..16];
            return "Jet-" + h;
        }
    }

    /// <summary>True si había otra instancia y se le ha pasado el mensaje (esta debe terminar).</summary>
    public static bool TrySendToRunning(string message)
    {
        // El que abre primero se queda el candado hasta que termina. Así dos Jet lanzados a la vez no usan los
        // mismos datos, y sin otro Jet abierto no se espera nada (conectar a ciegas costaba 250 ms en cada arranque).
        _mutex = new Mutex(false, PipeName);
        for (int i = 0; i < 20; i++)
        {
            bool first;
            try { first = _mutex.WaitOne(0); } catch (AbandonedMutexException) { first = true; }
            if (first && !WaitNamedPipe(@"\\.\pipe\" + PipeName, 1)) return false;
            try
            {
                AllowSetForegroundWindow(-1); // deja que la ventana abierta pase al frente
                using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                c.Connect(250);
                var b = Encoding.UTF8.GetBytes(message);
                c.Write(b, 0, b.Length);
                c.Flush();
                return true;
            }
            catch { if (first) return false; } // arrancando o cerrándose: se reintenta
        }
        return false;
    }

    static Mutex? _mutex;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WaitNamedPipe(string name, uint ms);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    public static void Listen(Action<string> onMessage)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await s.WaitForConnectionAsync();
                    using var r = new StreamReader(s, Encoding.UTF8);
                    var msg = await r.ReadToEndAsync();
                    onMessage(msg);
                }
                catch { await Task.Delay(500); }
            }
        });
    }
}
