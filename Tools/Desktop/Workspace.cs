using System.Diagnostics;
using System.IO;
using System.Text;

namespace DDove.Desktop;

public static class Workspace
{
    public static string Home { get; } = FindHome();
    public static string EnvironmentFolder => Path.Combine(Home, "Environment");
    public static string LocalSettings => Path.Combine(EnvironmentFolder, "Local");

    public static ProcessStartInfo Python(params string[] args)
    {
        var python = Environment.GetEnvironmentVariable("DDOVE_PYTHON");
        var info = new ProcessStartInfo(python ?? "py")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Home,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment["PYTHONUTF8"] = "1";
        if (python == null) info.ArgumentList.Add("-3");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    static string FindHome()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Tools", "dotnet11.py"))) return d.FullName;
        throw new DirectoryNotFoundException("请从 DDove 工作区启动");
    }
}
