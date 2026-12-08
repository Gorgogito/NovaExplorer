using System.Diagnostics;

namespace NovaExplorer.Tests;

/// <summary>Ejecuta tests/scriptlets/run.mjs (comportamiento real del JavaScript de los scriptlets). Se omite si no hay Node.</summary>
public class NodeScriptletTests
{
    private static string? FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "tests", "scriptlets", "run.mjs"))) return d.FullName;
        return null;
    }

    [Fact]
    public void ScriptletBehavior_PassesInNode()
    {
        var root = FindRoot();
        if (root is null) return;
        ProcessStartInfo psi = new("node", $"\"{Path.Combine(root, "tests", "scriptlets", "run.mjs")}\"")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception) { return; }   // sin Node: no se puede ejecutar
        using (p!)
        {
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            Assert.True(p.WaitForExit(60000), "Node no terminó");
            Assert.True(p.ExitCode == 0, output);
        }
    }
}
