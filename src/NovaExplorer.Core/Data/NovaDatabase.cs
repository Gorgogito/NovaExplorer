using Microsoft.Data.Sqlite;

namespace NovaExplorer.Core.Data;

/// <summary>Acceso a la base SQLite local (marcadores, historial, speed dial, ajustes).</summary>
public sealed class NovaDatabase
{
    private readonly string _connectionString;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovaExplorer", "nova.db");

    public NovaDatabase(string? path = null)
    {
        path ??= DefaultPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Initialize();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private void Initialize()
    {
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
    }
}
