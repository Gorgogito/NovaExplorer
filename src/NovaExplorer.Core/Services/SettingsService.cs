using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

public sealed class SettingsService(NovaDatabase db)
{
    public const string DefaultSearchTemplate = "https://duckduckgo.com/?q={0}";

    public string? Get(string key)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void Set(string key, string value)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public bool DarkTheme
    {
        get => Get("theme") != "light";
        set => Set("theme", value ? "dark" : "light");
    }

    public string SearchTemplate
    {
        get => Get("search") ?? DefaultSearchTemplate;
        set => Set("search", value);
    }

    /// <summary>Mejorar navegaciones http:// a https://.</summary>
    public bool HttpsUpgrade
    {
        get => Get("https_upgrade") != "0";
        set => Set("https_upgrade", value ? "1" : "0");
    }

    /// <summary>Quitar parámetros de rastreo (utm_*, fbclid…) de las URL.</summary>
    public bool StripTracking
    {
        get => Get("strip_tracking") != "0";
        set => Set("strip_tracking", value ? "1" : "0");
    }

    /// <summary>Días que se conserva el historial; 0 = siempre.</summary>
    public int HistoryDays
    {
        get => int.TryParse(Get("history_days"), out var d) && d > 0 ? d : 0;
        set => Set("history_days", value.ToString());
    }

    /// <summary>Suspender y descartar pestañas inactivas para ahorrar RAM y batería.</summary>
    public bool ResourceSaver
    {
        get => Get("resource_saver") != "0";
        set => Set("resource_saver", value ? "1" : "0");
    }

    /// <summary>Sitios (host) que nunca se suspenden ni descartan, separados por comas.</summary>
    public HashSet<string> KeepAwakeHosts
    {
        get => (Get("keep_awake_hosts") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        set => Set("keep_awake_hosts", string.Join(',', value));
    }

    /// <summary>Id del tema elegido ("system" sigue al de Windows). Sin valor: se deduce del ajuste antiguo claro/oscuro.</summary>
    public string ThemeId
    {
        get => Get("theme_id") is { Length: > 0 } id ? id : (DarkTheme ? "nova-dark" : "nova-light");
        set => Set("theme_id", value);
    }

    /// <summary>Imagen de fondo de la página de nueva pestaña (ruta de la copia reducida) o vacío.</summary>
    public string Wallpaper
    {
        get => Get("wallpaper") ?? "";
        set => Set("wallpaper", value);
    }

    /// <summary>Estilo de los emojis de color: "windows" o "noto" (Google).</summary>
    public string EmojiStyle
    {
        get => Get("emoji_style") == "noto" ? "noto" : "windows";
        set => Set("emoji_style", value == "noto" ? "noto" : "windows");
    }

    /// <summary>Color de acento personalizado (#RRGGBB) o null para el del tema.</summary>
    public string? Accent
    {
        get => Get("accent");
        set => Set("accent", value ?? "");
    }

    /// <summary>Modelo de Ollama que usa Aria (vacío: se elige el primero instalado, prefiriendo qwen2.5:3b).</summary>
    public string AriaModel
    {
        get => Get("aria_model") ?? "";
        set => Set("aria_model", value);
    }

    /// <summary>Dirección del servidor Ollama.</summary>
    public string OllamaUrl
    {
        get => Get("ollama_url") ?? "http://localhost:11434";
        set => Set("ollama_url", value);
    }

    /// <summary>"local" (Ollama, nada sale del equipo) o "cloud" (proveedor gratuito compatible con OpenAI, opcional).</summary>
    public string AriaProvider
    {
        get => Get("aria_provider") == "cloud" ? "cloud" : "local";
        set => Set("aria_provider", value);
    }

    public string CloudUrl { get => Get("aria_cloud_url") ?? ""; set => Set("aria_cloud_url", value); }
    public string CloudModel { get => Get("aria_cloud_model") ?? ""; set => Set("aria_cloud_model", value); }
    /// <summary>El usuario aceptó que el texto de las páginas se envíe al proveedor en la nube.</summary>
    public bool CloudConsent { get => Get("aria_cloud_ok") == "1"; set => Set("aria_cloud_ok", value ? "1" : "0"); }
}
