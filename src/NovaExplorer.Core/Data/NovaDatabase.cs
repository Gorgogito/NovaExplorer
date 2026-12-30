using Microsoft.Data.Sqlite;

namespace NovaExplorer.Core.Data;

/// <summary>Acceso a la base SQLite local (marcadores, historial, speed dial, ajustes).</summary>
public sealed class NovaDatabase
{
    private readonly string _connectionString;
    private readonly string _path;

    public static string DefaultPath => Path.Combine(AppPaths.DataDir, "nova.db");

    public NovaDatabase(string? path = null)
    {
        path ??= DefaultPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _path = path;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Initialize();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    /// <summary>Cambios de esquema, en orden. La versión aplicada se guarda en <c>PRAGMA user_version</c>; nunca se modifica uno ya publicado.</summary>
    private static readonly string[] Migrations =
    [
        "ALTER TABLE bookmarks ADD COLUMN folder TEXT NOT NULL DEFAULT ''",   // 1 (1.4.0): carpetas de marcadores
    ];

    private void Migrate(SqliteConnection c, bool existed)
    {
        using var get = c.CreateCommand();
        get.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(get.ExecuteScalar());
        if (version >= Migrations.Length) return;
        if (existed)
        {
            // Copia completa antes de tocar datos del usuario. Si no se puede hacer, no se migra.
            using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = $"{_path}.v{version}.bak", Pooling = false }.ToString());
            copy.Open();
            c.BackupDatabase(copy);
            // Sin historial: si no, seguiría en la copia después de que el usuario lo borre.
            using var strip = copy.CreateCommand();
            strip.CommandText = "DELETE FROM history";
            strip.ExecuteNonQuery();
            strip.CommandText = "VACUUM";
            strip.ExecuteNonQuery();
        }
        using var tx = c.BeginTransaction();
        for (var i = version; i < Migrations.Length; i++)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"{Migrations[i]}; PRAGMA user_version={i + 1}";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private void Initialize()
    {
        var existed = File.Exists(_path);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS bookmarks(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                title TEXT NOT NULL,
                url TEXT NOT NULL UNIQUE,
                created_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS history(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                title TEXT NOT NULL,
                url TEXT NOT NULL,
                visited_utc TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_history_visited ON history(visited_utc DESC);
            CREATE TABLE IF NOT EXISTS speed_dial(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                title TEXT NOT NULL,
                url TEXT NOT NULL UNIQUE,
                position INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS adblock_allow(
                host TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS workspaces(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                glyph TEXT NOT NULL,
                color TEXT NOT NULL,
                position INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS tab_groups(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                workspace_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                color TEXT NOT NULL,
                collapsed INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS session_tabs(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                workspace_id INTEGER NOT NULL,
                group_id INTEGER,
                url TEXT NOT NULL,
                title TEXT NOT NULL,
                pinned INTEGER NOT NULL DEFAULT 0,
                active INTEGER NOT NULL DEFAULT 0,
                position INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        Migrate(c, existed);
    }
}
