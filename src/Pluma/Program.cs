using System.Runtime;
using Pluma.Core;
using Pluma.UI;

namespace Pluma;

static class Program
{
    public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static readonly bool _trace = Environment.GetEnvironmentVariable("PLUMA_TRACE") == "1";
    public static bool Tracing => _trace;
    public static void Trace(string what)
    {
        if (_trace) File.AppendAllText(Paths.File("trace.log"), $"{Clock.ElapsedMilliseconds,6} ms  {what}\n");
    }

    [STAThread]
    static int Main(string[] args)
    {
        // Herramientas de desarrollo: compilar el motor de filtros que viaja con el navegador.
        if (args.Length >= 2 && args[0] == "--update-filters")
        {
            var log = new List<string>();
            try
            {
                Adblock.UpdateAsync(args[1], s => { lock (log) log.Add(s); }).GetAwaiter().GetResult();
                log.Add("OK");
            }
            catch (Exception ex) { log.Add("ERROR " + ex); }
            File.WriteAllLines(Path.Combine(args[1], "update.log"), log);
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--make-icon")
        {
            Icons.WriteAppIcon(args[1]);
            return 0;
        }

        var startUrl = StartTarget(args);
        // Jet ya abierto (p. ej. al pulsar un enlace en otra app): se le pasa la dirección y esta copia termina.
        if (SingleInstance.TrySendToRunning(startUrl ?? "")) return 0;

        // Versión nueva preparada que no llegó a instalarse al cerrar (corte de luz, apagado de Windows).
        if (Updater.Install()) { Updater.Launch(startUrl); return 0; }

        MigrateFromPluma();
        // Perfil de JIT persistente: el segundo arranque reutiliza lo aprendido.
        Directory.CreateDirectory(Paths.Root);
        ProfileOptimization.SetProfileRoot(Paths.Root);
        ProfileOptimization.StartProfile("arranque.jit");

        // Ajustes en paralelo con la preparación de Windows Forms (se esperan antes de crear la ventana).
        var settings = Task.Run(Store.Load);
        ApplicationConfiguration.Initialize();
        settings.Wait();
        Trace("main: ajustes cargados");
        Adblock.Start(); // carga el motor en paralelo mientras se pinta la ventana
        // Un fallo en un detalle de la interfaz no debe tumbar el navegador: se anota y se sigue.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError(e.ExceptionObject as Exception);
        Trace("main: winforms listo");
        // Varias ventanas (la privada es otra ventana): la aplicación acaba al cerrar la última.
        _ctx = new ApplicationContext();
        MainForm.OpenInitialWindows(startUrl);
        // En cualquier ventana que siga abierta (la primera puede haberse cerrado).
        var ui = SynchronizationContext.Current!;
        Sync.Ui = ui;
        SingleInstance.Listen(msg => ui.Post(_ => MainForm.OpenFromOtherInstance(msg), null));
        Application.Run(_ctx);
        Store.FlushAll();
        bool updated = Updater.Install();
        if (Updater.Restart) Updater.Launch();
        else if (updated) Trace("actualización instalada");
        return 0;
    }

    /// <summary>Dirección con la que se abre Jet: una URL o un archivo (se convierte a file:///).</summary>
    static string? StartTarget(string[] args)
    {
        var a = args.FirstOrDefault(x => !x.StartsWith("--"));
        if (string.IsNullOrWhiteSpace(a)) return null;
        try { if (File.Exists(a)) return new Uri(Path.GetFullPath(a)).AbsoluteUri; } catch { }
        return a;
    }

    /// <summary>True si en este arranque se han traído los datos del antiguo "Pluma".</summary>
    public static bool Migrated { get; private set; }

    /// <summary>
    /// El navegador se llamaba Pluma: su carpeta de datos (perfil, ajustes, marcadores, extensiones…)
    /// se traslada entera a la de Jet la primera vez. Es un cambio de nombre en el mismo disco: instantáneo.
    /// </summary>
    static void MigrateFromPluma()
    {
        if (Environment.GetEnvironmentVariable("PLUMA_HOME") is { Length: > 0 } || Directory.Exists(Paths.Root)) return;
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pluma");
        if (!Directory.Exists(old)) return;
        try { Directory.Move(old, Paths.Root); Migrated = true; }
        catch { /* Pluma abierto o sin permiso: Jet empieza con datos nuevos y Pluma queda intacto */ }
    }

    public static void LogError(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            var path = Paths.File("errores.log");
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path); // nunca crece sin límite
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

    static ApplicationContext? _ctx;
    static int _openWindows;

    /// <summary>Cada ventana de Jet (normal o privada) se apunta al abrirse y se borra al cerrarse.</summary>
    public static void WindowOpened() => _openWindows++;
    public static void WindowClosed()
    {
        if (--_openWindows <= 0) _ctx?.ExitThread();
    }
}
