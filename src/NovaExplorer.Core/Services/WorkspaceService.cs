using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

public sealed record Workspace(long Id, string Name, string Glyph, string Color);
public sealed record TabGroupInfo(long Id, long WorkspaceId, string Name, string Color, bool Collapsed);
public sealed record SessionTab(long WorkspaceId, long? GroupId, string Url, string Title, bool Pinned, bool Active);

/// <summary>Workspaces, grupos de pestañas y sesión (pestañas abiertas) persistidos en SQLite.</summary>
public sealed class WorkspaceService
{
    public static readonly string[] Palette = ["#7C6CFF", "#2EC4B6", "#FF6B6B", "#FFB454", "#4CC9F0", "#9BDE7E", "#F15BB5", "#B0B3C0"];
    private readonly NovaDatabase _db;

    public WorkspaceService(NovaDatabase db)
    {
        _db = db;
        if (GetWorkspaces().Count == 0)
        {
            AddWorkspace("Personal", "", Palette[0]);
            AddWorkspace("Trabajo", "", Palette[1]);
        }
    }

    public List<Workspace> GetWorkspaces()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,name,glyph,color FROM workspaces ORDER BY position,id";
        var list = new List<Workspace>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new Workspace(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    public Workspace AddWorkspace(string name, string glyph, string? color = null)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO workspaces(name,glyph,color,position)
            VALUES($n,$g,$c,(SELECT COALESCE(MAX(position),0)+1 FROM workspaces));
            SELECT last_insert_rowid();
            """;
        var all = GetWorkspaces();
        color ??= Palette[all.Count % Palette.Length];
        name = string.IsNullOrWhiteSpace(name) ? "Espacio" : name.Trim();
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$g", glyph);
        cmd.Parameters.AddWithValue("$c", color);
        return new Workspace((long)cmd.ExecuteScalar()!, name, glyph, color);
    }

    public void RenameWorkspace(long id, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        Exec("UPDATE workspaces SET name=$n WHERE id=$i", ("$n", name.Trim()), ("$i", id));
    }

    /// <summary>Cambia nombre, icono (glifo de Segoe Fluent Icons o emoji) y color. Ignora valores vacíos.</summary>
    public void UpdateWorkspace(long id, string name, string glyph, string color)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(glyph) || string.IsNullOrWhiteSpace(color)) return;
        Exec("UPDATE workspaces SET name=$n, glyph=$g, color=$c WHERE id=$i", ("$n", name.Trim()), ("$g", glyph), ("$c", color), ("$i", id));
    }

    /// <summary>Elimina el workspace y su sesión. Siempre debe quedar al menos uno: devuelve false si era el único.</summary>
    public bool DeleteWorkspace(long id)
    {
        if (GetWorkspaces().Count <= 1) return false;
        Exec("DELETE FROM session_tabs WHERE workspace_id=$i", ("$i", id));
        Exec("DELETE FROM tab_groups WHERE workspace_id=$i", ("$i", id));
        Exec("DELETE FROM workspaces WHERE id=$i", ("$i", id));
        return true;
    }

    // ── Grupos ──

    public List<TabGroupInfo> GetGroups()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,workspace_id,name,color,collapsed FROM tab_groups ORDER BY id";
        var list = new List<TabGroupInfo>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new TabGroupInfo(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetInt32(4) != 0));
        return list;
    }

    public TabGroupInfo AddGroup(long workspaceId, string name, string? color = null)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO tab_groups(workspace_id,name,color,collapsed) VALUES($w,$n,$c,0); SELECT last_insert_rowid();";
        color ??= Palette[(int)(DateTime.UtcNow.Ticks % Palette.Length)];
        name = string.IsNullOrWhiteSpace(name) ? "Grupo" : name.Trim();
        cmd.Parameters.AddWithValue("$w", workspaceId);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$c", color);
        return new TabGroupInfo((long)cmd.ExecuteScalar()!, workspaceId, name, color, false);
    }

    public void UpdateGroup(TabGroupInfo g) =>
        Exec("UPDATE tab_groups SET name=$n,color=$c,collapsed=$x WHERE id=$i",
            ("$n", g.Name), ("$c", g.Color), ("$x", g.Collapsed ? 1 : 0), ("$i", g.Id));

    public void DeleteGroup(long id)
    {
        Exec("UPDATE session_tabs SET group_id=NULL WHERE group_id=$i", ("$i", id));
        Exec("DELETE FROM tab_groups WHERE id=$i", ("$i", id));
    }

    // ── Sesión ──

    public void SaveSession(IReadOnlyList<SessionTab> tabs)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        using (var del = c.CreateCommand()) { del.Transaction = tx; del.CommandText = "DELETE FROM session_tabs"; del.ExecuteNonQuery(); }
        var pos = 0;
        foreach (var t in tabs)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO session_tabs(workspace_id,group_id,url,title,pinned,active,position) VALUES($w,$g,$u,$t,$p,$a,$o)";
            cmd.Parameters.AddWithValue("$w", t.WorkspaceId);
            cmd.Parameters.AddWithValue("$g", t.GroupId is { } g ? g : DBNull.Value);
            cmd.Parameters.AddWithValue("$u", t.Url);
            cmd.Parameters.AddWithValue("$t", t.Title);
            cmd.Parameters.AddWithValue("$p", t.Pinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$a", t.Active ? 1 : 0);
            cmd.Parameters.AddWithValue("$o", pos++);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public List<SessionTab> LoadSession()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT workspace_id,group_id,url,title,pinned,active FROM session_tabs ORDER BY position";
        var list = new List<SessionTab>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new SessionTab(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetInt32(4) != 0, r.GetInt32(5) != 0));
        return list;
    }

    private void Exec(string sql, params (string, object)[] ps)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
        cmd.ExecuteNonQuery();
    }
}
