using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DDove.Versions;

internal record Selection(string Development, string Release, string Engine);
internal record Profile(string Notice, string Output);
internal record Settings(Selection Current, Dictionary<string, Profile> Profiles,
    Dictionary<string, string> Samples, string Error);

internal static class Backend
{
    internal static async Task<Settings> Describe()
    {
        var json = new StringBuilder();
        var code = await Run(["describe"], line => json.AppendLine(line));
        if (code != 0) throw new IOException(json.ToString());
        return JsonSerializer.Deserialize<Settings>(json.ToString(), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("未读取到版本配置");
    }

    internal static async Task<int> Run(string[] args, Action<string> append, string? log = null)
    {
        var info = new ProcessStartInfo("py")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Workspace.Home,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["PYTHONUNBUFFERED"] = "1";
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        foreach (string value in new[] { "-3", "-u", "Tools/versions.py" }.Concat(args)) info.ArgumentList.Add(value);
        if (log != null) Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        using var file = log == null ? null : new StreamWriter(log, false, new UTF8Encoding(false)) { AutoFlush = true };
        using var child = Process.Start(info) ?? throw new IOException("无法启动 Python");
        // Read both streams on the UI context. Only one append can run at a time.
        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is string line)
            {
                file?.WriteLine(line);
                append(line);
            }
        }
        await Task.WhenAll(Read(child.StandardOutput), Read(child.StandardError), child.WaitForExitAsync());
        return child.ExitCode;
    }
}
