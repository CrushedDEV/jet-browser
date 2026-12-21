using Microsoft.Web.WebView2.Core;

namespace Pluma.Browser;

/// <summary>Una pestaña. La vista web se crea solo cuando hace falta (carga perezosa).</summary>
sealed class Tab
{
    static int _nextId;
    public int Id = Interlocked.Increment(ref _nextId);
    /// <summary>Al restaurar la sesión: los ids nuevos no chocan con los guardados (solo hilo de interfaz).</summary>
    public static void EnsureIdAbove(int id) { if (_nextId < id) _nextId = id; }

    public CoreWebView2Controller? Controller;
    public CoreWebView2? Core;
    public bool Creating;

    public string Url = "";
    public string Title = "Nueva pestaña";
    public Image? Favicon;
    public bool Loading;
    public bool Audible;
    public bool Muted;
    public int Blocked;

    // Organización
    public bool Pinned;
    public int GroupId;          // 0 = sin grupo
    public string SpaceId = "";  // espacio de trabajo
    public int OpenerId;         // pestaña que la abrió (árbol)
    public bool TreeCollapsed;   // hijas plegadas (árbol)
    public int Depth;            // calculado al disponer el árbol
    public int SplitId;          // 0 = no está en vista dividida
    public DateTime LastActive = DateTime.UtcNow;
    public Bitmap? Thumb;        // miniatura para la vista previa al pasar el ratón
    public Color? ThemeColor;    // color de la web (meta theme-color)
    public bool Readerable;      // la página admite modo lectura
    public string Profile = "";  // perfil del motor (según el espacio)
    public bool Floating;        // vista flotante o panel lateral: escudos y modo oscuro, pero no es una pestaña
    public bool ReducedMotion;   // estado aplicado de "Reducir animaciones" en esta vista
    public bool Committed;       // ya ha mostrado algún documento (una descarga en pestaña nueva no llega a hacerlo)
    public string LastVisit = "";  // última dirección anotada en el historial
    public int Crashes;
    public DateTime LastCrash;

    /// <summary>URL de la navegación principal en curso (para distinguirla de iframes).</summary>
    public string PendingNav = "";
    /// <summary>URL del documento principal: origen de las peticiones para el bloqueador.</summary>
    public string TopUrl = "";
    public bool ShieldsOff;
    public string? SiteScriptId;
    public string SiteScriptHost = "";
    public string? SiteScript;
    public Task? SiteScriptTask;
    public bool GotHello;
    public DateTime HiddenSince = DateTime.MaxValue;
    public DateTime LastMiddleClick;
    public bool Suspended;

    // Disposición en la tira o lista de pestañas (en píxeles).
    public RectangleF Bounds;
    public float AnimX = float.NaN;

    /// <summary>La vista ya no existe (descargada o motor caído): la pestaña queda dormida con su dirección.</summary>
    public void Unload()
    {
        Controller = null; Core = null;
        SiteScriptId = null; SiteScriptHost = ""; SiteScript = null; SiteScriptTask = null;
        Loading = Audible = Suspended = Readerable = ReducedMotion = GotHello = false;
        HiddenSince = DateTime.UtcNow;
    }

    public bool IsNewTab => Url.Length == 0 || Url.StartsWith(Pluma.UI.MainForm.NewTabUrl, StringComparison.Ordinal);
    public string Host => Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : "";
    public bool IsInternal => Url.StartsWith("https://jet.local/", StringComparison.Ordinal);
}
