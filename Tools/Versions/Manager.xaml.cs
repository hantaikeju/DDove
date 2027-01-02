using Microsoft.Win32;
using System.Diagnostics;

namespace DDove.Versions;

internal partial class Manager : Window
{
    Settings? settings;
    bool busy;
    string? project;
    string Dev => Dev11.IsChecked == true ? "11" : "10";
    string Release => Release11.IsChecked == true ? "11" : "10";
    Profile Active => settings!.Profiles[Dev + "/" + Release];
    bool Changed => settings != null && (settings.Error != "" || settings.Current.Development != Dev || settings.Current.Release != Release);
    static string Projects => Path.Combine(Workspace.Home, "Projects");
    double previousHeight;
    int logLength;

    internal Manager()
    {
        InitializeComponent();
        Max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        Min.Click += (_, _) => WindowState = WindowState.Minimized;
        Exit.Click += (_, _) => Close();
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        Closing += (_, e) => { if (busy) { e.Cancel = true; ShowStatus("请等待当前任务结束再关闭窗口"); } };
        Activated += (_, _) => Safe(() => { Theme.Reload(); UpdateTheme(); });
        EnvironmentButton.Click += (_, _) => Safe(() => OpenFolder(Workspace.EnvironmentFolder));
        ThemeButton.Click += (_, _) => Menus.AppearanceMenu(ThemeButton, false, Safe, mode => { Theme.Apply(mode); UpdateTheme(); });
        UpdateTheme();
        foreach (var radio in new[] { Dev10, Dev11, Release10, Release11 })
            radio.Checked += (_, _) => Refresh();
        Pick.SizeChanged += (_, _) => ProjectName.MaxWidth = Math.Max(0, Pick.ActualWidth - 54);
        Pick.Click += (_, _) => Safe(() => BrowseProject());
        ProjectFolder.Click += (_, _) => Safe(() => OpenFolder(Path.GetDirectoryName(project!)!));
        Open.Click += (_, _) => Safe(() => OpenFolder(Active.Output));
        Terminal.Click += (_, _) => ToggleLog();
        Status.MouseLeftButtonUp += (_, _) => ToggleLog();
        foreach (var (button, command) in new[] { (Editor, "editor"), (Publish, "publish"), (Verify, "verify"), (Runtime, "runtime"), (Save, "save") })
            button.Click += async (_, _) => await Execute(command);
    }

    internal async Task Initialize(string[] args)
    {
        settings = await Backend.Describe();
        Engine.Text = $"Godot {string.Join(".", settings.Current.Engine.Split('.').Take(2))} .NET    ·    Windows x64    ·    引擎已锁定";
        Engine.ToolTip = settings.Current.Engine;
        Sample.ItemsSource = settings.Samples;
        Sample.SelectedIndex = 0;
        bool direct = args.FirstOrDefault() == "--editor";
        var options = args.Skip(direct ? 1 : 0).ToList();
        string dev = settings.Current.Development;
        if (options.FirstOrDefault() is "net10" or "net11")
        {
            dev = options[0][3..];
            options.RemoveAt(0);
        }
        (dev == "11" ? Dev11 : Dev10).IsChecked = true;
        (settings.Current.Release == "11" ? Release11 : Release10).IsChecked = true;
        Body.IsEnabled = Tests.IsEnabled = true;
        Refresh();
        ProjectFolder.IsEnabled = false;
        if (options.Count > 0) SelectProject(Path.GetFullPath(options.Single(), Workspace.Home));
        else if (Directory.Exists(Projects))
        {
            var found = Directory.EnumerateDirectories(Projects)
                .Select(d => Path.Combine(d, "Client", "project.godot")).Where(File.Exists).Take(2).ToArray();
            if (found.Length == 1) SelectProject(found[0]);
        }
        if (settings.Error != "") { Fail(settings.Error); return; }
        if (direct && await Execute("editor")) Close();
    }

    void SelectProject(string path)
    {
        if (Directory.Exists(path))
            path = File.Exists(Path.Combine(path, "project.godot")) ? Path.Combine(path, "project.godot") : Path.Combine(path, "Client", "project.godot");
        if (!File.Exists(path) || Path.GetFileName(path) != "project.godot") throw new IOException("请选择包含 project.godot 的工程");
        project = path;
        var folder = Directory.GetParent(path)!;
        if (folder.Name.Equals("Client", StringComparison.OrdinalIgnoreCase) && folder.Parent != null)
            folder = folder.Parent;
        ProjectName.Text = folder.Name + "   /   project.godot";
        Pick.ToolTip = path + "\n点击选择其他工程";
        ProjectFolder.IsEnabled = true;
    }
    bool BrowseProject()
    {
        var picker = new OpenFileDialog
        {
            Title = "选择 Godot 客户端",
            Filter = "Godot 工程|project.godot",
            InitialDirectory = Directory.Exists(Projects) ? Projects : Workspace.Home
        };
        if (picker.ShowDialog(this) != true) return false;
        SelectProject(picker.FileName);
        return true;
    }
    void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) { ShowStatus("尚无产物，请先发布样例"); return; }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
    internal void UpdateTheme()
    {
        ThemeButton.Tag = Theme.Icon;
        ThemeButton.Content = Theme.Label;
    }
    void Refresh()
    {
        if (settings == null) return;
        Notice.Text = Active.Notice;
        Notice.SetResourceReference(TextBlock.ForegroundProperty, Dev != Release || Release == "11" ? "Amber" : "Sub");
        Save.IsEnabled = Changed;
        ShowStatus(Changed ? "已切换，仅本次生效" : "就绪");
    }
    void ToggleLog()
    {
        bool open = LogPanel.Visibility != Visibility.Visible;
        LogPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (WindowState != WindowState.Normal) return;
        if (open)
        {
            previousHeight = Height;
            Height = Math.Max(Height, Math.Min(Height + 130, SystemParameters.WorkArea.Bottom - Top - 10));
        }
        else if (previousHeight > 0) Height = previousHeight;
    }
    void ShowStatus(string message, string tone = "Dim")
    {
        Status.Text = message;
        Status.ToolTip = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, tone);
    }
    void Safe(Action action)
    {
        try { action(); } catch (Exception ex) { Fail(ex.Message); }
    }
    void Fail(string message)
    {
        ShowStatus("操作未完成，请查看日志", "Danger");
        Append(message);
        if (LogPanel.Visibility != Visibility.Visible) ToggleLog();
    }
    void Append(string line)
    {
        Log.AppendText(line + Environment.NewLine);
        logLength += line.Length + Environment.NewLine.Length;
        if (logLength > 90000)
        {
            Log.Text = Log.Text[^60000..];
            logLength = 60000;
        }
        Log.ScrollToEnd();
    }
    internal string[] Arguments(string command)
    {
        var args = new List<string> { command, "--development", Dev, "--release", Release };
        if (command == "editor") args.AddRange(["--project", project!]);
        if (command == "publish") args.AddRange(["--sample", (string)Sample.SelectedValue]);
        return args.ToArray();
    }

    internal async Task<bool> Execute(string command)
    {
        if (busy || settings == null) return false;
        try
        {
            if (command == "editor" && project == null && !BrowseProject()) return false;
            busy = true;
            Body.IsEnabled = Tests.IsEnabled = false;
            ShowStatus(command == "save" ? "正在保存…" : "执行中，点击查看日志…", "Mint");
            Log.Clear();
            logLength = 0;
            string? log = command == "save" ? null : Path.Combine(Workspace.Home, "Output", "versions.log");
            int code = await Backend.Run(Arguments(command), Append, log);
            if (code != 0) { Fail($"退出码 {code}"); return false; }
            if (command == "save")
            {
                settings = settings with { Current = new(Dev, Release, settings.Current.Engine), Error = "" };
                Refresh();
                ShowStatus("已保存为本机默认", "Mint");
            }
            else ShowStatus(command == "editor" ? "已启动 Godot" : "执行成功", "Mint");
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
        finally { busy = false; Body.IsEnabled = Tests.IsEnabled = true; }
    }
}
