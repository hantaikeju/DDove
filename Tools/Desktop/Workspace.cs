using System.IO;

namespace DDove.Desktop;

public static class Workspace
{
    public static string Home { get; } = FindHome();
    static string FindHome()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Tools", "dotnet11.py"))) return d.FullName;
        throw new DirectoryNotFoundException("请从 DDove 工作区启动");
    }
}
