using System.Text.Json;

namespace NovaExplorer.Core.Services;

/// <summary>Atajos de teclado configurables: acción -> combinación ("ctrl+shift+t"). Los cambios se guardan como JSON en ajustes.</summary>
public sealed class ShortcutMap
{
    public static readonly IReadOnlyDictionary<string, (string Label, string Default)> Actions = new Dictionary<string, (string, string)>
    {
        ["newtab"] = ("Nueva pestaña", "ctrl+t"),
        ["closetab"] = ("Cerrar pestaña", "ctrl+w"),
        ["reopen"] = ("Reabrir pestaña cerrada", "ctrl+shift+t"),
        ["address"] = ("Barra de direcciones", "ctrl+l"),
        ["nexttab"] = ("Pestaña siguiente", "ctrl+tab"),
        ["prevtab"] = ("Pestaña anterior", "ctrl+shift+tab"),
        ["private"] = ("Ventana privada", "ctrl+shift+n"),
        ["bookmark"] = ("Marcador", "ctrl+d"),
        ["bookmarks"] = ("Administrar marcadores", "ctrl+shift+b"),
        ["history"] = ("Historial", "ctrl+h"),
        ["cleardata"] = ("Borrar datos de navegación", "ctrl+shift+delete"),
        ["downloads"] = ("Descargas", "ctrl+j"),
        ["tabsearch"] = ("Buscar en pestañas", "ctrl+space"),
        ["sidebar"] = ("Mostrar/ocultar barra lateral", "ctrl+shift+s"),
        ["nextws"] = ("Workspace siguiente", "ctrl+shift+arrowdown"),
        ["prevws"] = ("Workspace anterior", "ctrl+shift+arrowup"),
        ["newgroup"] = ("Agrupar pestaña en un grupo nuevo", "ctrl+shift+g"),
        ["reload"] = ("Recargar", "f5"),
        ["back"] = ("Atrás", "alt+arrowleft"),
        ["forward"] = ("Adelante", "alt+arrowright"),
        ["devtools"] = ("Herramientas de desarrollo", "f12"),
    };

    private readonly SettingsService _settings;
    private Dictionary<string, string> _overrides;

    public ShortcutMap(SettingsService settings)
    {
        _settings = settings;
        _overrides = Load();
    }

    /// <summary>Vuelve a leer los ajustes (los pudo cambiar la sincronización).</summary>
    public void Reload() => _overrides = Load();

    private Dictionary<string, string> Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(_settings.Get("shortcuts") ?? "{}") ?? []; }
        catch (JsonException) { return []; }
    }

    public string Get(string action) =>
        _overrides.TryGetValue(action, out var c) ? c : Actions[action].Default;

    public void Set(string action, string combo)
    {
        if (!Actions.ContainsKey(action)) return;
        combo = Normalize(combo);
        if (combo == Actions[action].Default) _overrides.Remove(action); else _overrides[action] = combo;
        _settings.Set("shortcuts", JsonSerializer.Serialize(_overrides));
    }

    public void ResetAll()
    {
        _overrides = [];
        _settings.Set("shortcuts", "{}");
    }

    /// <summary>Acción asignada a la combinación, o null.</summary>
    public string? Resolve(string combo)
    {
        foreach (var a in Actions.Keys) if (Get(a) == combo) return a;
        return null;
    }

    /// <summary>Otra acción que ya usa esa combinación (para avisar de conflictos).</summary>
    public string? Conflict(string action, string combo)
    {
        combo = Normalize(combo);
        foreach (var a in Actions.Keys) if (a != action && Get(a) == combo) return a;
        return null;
    }

    public static string Normalize(string combo) => string.Join('+', combo.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries));

    public static string Display(string combo) => string.Join('+', combo.Split('+').Select(p => p switch
    {
        "ctrl" => "Ctrl", "alt" => "Alt", "shift" => "Mayús", "space" => "Espacio", "tab" => "Tab",
        "arrowleft" => "←", "arrowright" => "→", "arrowup" => "↑", "arrowdown" => "↓", "delete" => "Supr",
        _ => p.Length <= 3 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..],
    }));
}
