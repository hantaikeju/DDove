global using System.IO;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
using System.Diagnostics;
using System.Text;

namespace DDove.LubanEditor;

internal partial class Editor
{
    internal static readonly string Home = Workspace.Home;
    static readonly string Last = Path.Combine(Workspace.LocalSettings, "luban-editor-last.txt");
    internal static async Task<(int Exit, string Log)> Generate(string game, string target, bool validate, bool full)
    {
        var start = new ProcessStartInfo("py")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Home
        };
        start.Environment["PYTHONUTF8"] = "1";
        foreach (string a in new[] { "-3", "Tools/luban.py", game, "--target", target }) start.ArgumentList.Add(a);
        if (validate) start.ArgumentList.Add("--validate"); else if (full) start.ArgumentList.Add("--full");
        using var process = Process.Start(start) ?? throw new IOException("无法启动 Python");
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        return (process.ExitCode, (await output) + (await errors));
    }
}
