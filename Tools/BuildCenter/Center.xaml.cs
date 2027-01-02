using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDove.BuildCenter;

internal partial class Center : Window
{
    static readonly string Output = Path.Combine(Workspace.Home, "Output", "BuildCenter");
    static readonly string Games = Path.Combine(Workspace.Home, "Projects");
    string Selected => (string)Project.SelectedItem;
    string Platform => (string)Target.SelectedValue;
    string ChannelId => (string)Channel.SelectedValue;
    string Adapter => ((PlatformInfo)Target.SelectedItem).Adapter;
    string BuildRoot => Selected == "AssetSmoke" ? Path.Combine(Workspace.Home, "Framework", "Tests", "Smoke", "Assets")
        : Path.Combine(Games, Selected, "Build");
    record PlatformInfo(string Id, string Name, string Adapter, Profile[] Channels);
    record Profile(string Id, string Name, int PackMiB, string Cdn, string AppId, string Digest, string? Error, string? Environment)
    {
        public string Label => Id == Name || (Id == "default" && Name == "默认") ? Name : $"{Name} · {Id}";
    }
    record Selection(string Project, string Platform, string Channel, string Digest);
    readonly Dictionary<Selection, (int Mode, string Budget, string Cdn)> drafts = new();
    Selection? active;
    string? output;
    bool busy;
    Process? server;

    internal Center(bool test)
    {
        InitializeComponent();
        Max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        Min.Click += (_, _) => WindowState = WindowState.Minimized;
        Exit.Click += (_, _) => Close();
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        Closing += (_, e) => { if (busy) { e.Cancel = true; Status.Text = "请等待打包结束再关闭"; } };
        Appearance.Click += (_, _) => Menus.AppearanceMenu(Appearance, false, Safe, mode => { Theme.Apply(mode); UpdateTheme(); });
        Activated += (_, _) => Safe(() => { Theme.Reload(); UpdateTheme(); });
        UpdateTheme();
        Project.Items.Add("AssetSmoke");
        if (Directory.Exists(Games))
            foreach (var dir in Directory.EnumerateDirectories(Games).Order())
                if (File.Exists(Path.Combine(dir, "Build", "package.json"))) Project.Items.Add(Path.GetFileName(dir));
        Project.SelectedIndex = !test && Project.Items.Count == 2 ? 1 : 0;
        Project.SelectionChanged += async (_, _) => await LoadCatalog(false);
        Target.SelectionChanged += (_, _) =>
        {
            if (Target.SelectedItem is not PlatformInfo info) return;
            Channel.ItemsSource = info.Channels;
            Channel.SelectedIndex = 0;
        };
        Channel.SelectionChanged += (_, _) => { if (Channel.SelectedItem is Profile profile) Refresh(profile); };
        Reload.Click += async (_, _) => await LoadCatalog(true);
        EditCdn.Click += (_, _) => Safe(() =>
        {
            var settings = Path.Combine(BuildRoot, "BuildSettings.json");
            if (!File.Exists(settings)) throw new FileNotFoundException("请刷新项目配置", settings);
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
                { UseShellExecute = false, ArgumentList = { settings } });
        });
        Profiles.Click += (_, _) => Safe(() =>
        {
            string folder = Path.Combine(BuildRoot, "Channels", Platform);
            ShowFolder(Directory.CreateDirectory(folder).FullName);
        });
        History.Click += (_, _) => Safe(() => ShowFolder(Directory.CreateDirectory(Output).FullName));
        Open.Click += (_, _) => Safe(() => ShowFolder(output!));
        Closed += (_, _) => StopPreview();
        Preview.Click += async (_, _) =>
        {
            if (server != null) { StopPreview(); return; }
            try
            {
                string url = await StartPreview();
                if (server != null) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { StopPreview(); Status.Text = ex.Message; }
        };
        Preset.Click += (_, _) => Safe(() =>
        {
            string path = BuildRoot;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.Combine(path, "package.json")}\"") { UseShellExecute = true });
        });
        Verify.Click += async (_, _) => await Run(true);
        Build.Click += async (_, _) => await Run(false);
    }

    internal async Task LoadCatalog(bool keepSelection = false)
    {
        StopPreview();
        var targetId = Target.SelectedValue;
        var channelId = keepSelection ? Channel.SelectedValue : null;
        Settings.IsEnabled = Actions.IsEnabled = Open.IsEnabled = Preview.IsEnabled = Profiles.IsEnabled = false;
        Status.Text = "正在读取渠道…";
        Result.Text = "";
        output = null;
        Channel.ItemsSource = Target.ItemsSource = null;
        try
        {
            var info = Workspace.Python("Tools/package.py", "--project", Selected, "--list-channels");
            using var process = Process.Start(info) ?? throw new IOException("无法启动 Python");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync());
            if (process.ExitCode != 0) throw new IOException(await stderr);
            var catalog = JsonSerializer.Deserialize<PlatformInfo[]>(await stdout, JsonSerializerOptions.Web);
            if (catalog == null || catalog.Length == 0) throw new IOException("平台清单为空");
            Target.ItemsSource = catalog;
            Target.SelectedValue = targetId ?? catalog[0].Id;
            if (Target.SelectedIndex < 0) Target.SelectedIndex = 0;
            if (channelId != null && Channel.Items.OfType<Profile>().Any(c => c.Id == (string)channelId))
                Channel.SelectedValue = channelId;
            Profiles.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Status.Text = "读取渠道失败，请检查项目后刷新";
            Log.Text = ex.Message;
        }
        finally { Settings.IsEnabled = true; }
    }

    static void ShowFolder(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    void UpdateTheme()
    {
        Appearance.Content = Theme.Label;
        Appearance.Tag = Theme.Icon;
    }

    void StopPreview()
    {
        if (server == null) return;
        server.StandardInput.Close();
        server.Dispose();
        server = null;
        Preview.Content = "浏览器预览";
        Preview.Tag = "Play";
        Status.Text = "预览已停止";
    }

    async Task<string> StartPreview()
    {
        if (Adapter != "browser" || output == null) throw new InvalidOperationException("请先构建网页");
        var info = Workspace.Python("-u", "Tools/preview_web.py", output, "--parent");
        info.RedirectStandardInput = true;
        var process = server = Process.Start(info) ?? throw new IOException("无法启动本地预览");
        Actions.IsEnabled = Settings.IsEnabled = Preview.IsEnabled = false;
        try
        {
            string? url = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (string.IsNullOrEmpty(url))
                throw new IOException("无法启动预览 " + await process.StandardError.ReadToEndAsync());
            if (!Regex.IsMatch(url, @"^http://127\.0\.0\.1:\d+/$")) throw new IOException("预览地址无效");
            Preview.Content = "停止预览";
            Preview.Tag = "Close";
            Status.Text = url;
            return url;
        }
        finally { Actions.IsEnabled = Settings.IsEnabled = Preview.IsEnabled = true; }
    }

    void Refresh(Profile profile)
    {
        StopPreview();
        Preview.Visibility = Adapter == "browser" ? Visibility.Visible : Visibility.Collapsed;
        Preview.IsEnabled = false;
        if (active is { } old)
            drafts[old] = (Mode.SelectedIndex, Budget.Text, Cdn.Text);
        active = null;
        output = null;
        Open.IsEnabled = false;
        Result.Text = "";
        Actions.IsEnabled = profile.Error == null;
        Channel.ToolTip = profile.Label;
        if (profile.Error != null)
        {
            Status.Text = "请修正渠道配置后刷新";
            Log.Text = profile.Error;
            Web.Visibility = Native.Visibility = Visibility.Collapsed;
            return;
        }
        active = new(Selected, Platform, ChannelId, profile.Digest);
        var current = drafts.GetValueOrDefault(active, (0, profile.PackMiB.ToString(), profile.Cdn));
        (Mode.SelectedIndex, Budget.Text, Cdn.Text) = current;
        Cdn.IsReadOnly = !string.IsNullOrEmpty(profile.Environment);
        ManualCdn.Visibility = Cdn.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        ManagedCdn.Visibility = Cdn.IsReadOnly ? Visibility.Visible : Visibility.Collapsed;
        CdnLabel.Text = $"CDN · {profile.Environment}";
        Cdn.ToolTip = Cdn.IsReadOnly
            ? "在环境配置中填写 HTTPS 根目录，平台和渠道自动追加。保存后点刷新。"
            : "仅生成文件，不上传。使用 HTTPS 地址，请勿填写密钥。";
        bool native = Adapter == "windows";
        Web.Visibility = native ? Visibility.Collapsed : Visibility.Visible;
        Native.Visibility = native ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = "就绪";
        Log.Text = native ? "预检会核对项目、桥接依赖和 Windows 模板。\n\n构建完成后可打开产物目录查看报告。"
            : Adapter == "browser" ? "生成独立网页和按需加载的 PCK。\n\n打包后点击「浏览器预览」。服务只监听本机。切换项目、平台或渠道、重新预检、打包或关闭窗口会停止服务。\n\n留空 CDN 地址即可在本机验证全部资源。"
            : "每次构建生成新的开发者工具工程。\n\n增量模式仅复用通过校验的独立资源包。启动包始终重新生成。\n\n填写 CDN 地址后仅生成待分发文件，不会上传。";
        if (Cdn.IsReadOnly)
            Log.Text = $"BuildSettings.json · {profile.Environment}\n\n" +
                (native ? "Windows 本地资源，按项目预设打包" : profile.Cdn.Length == 0 ? "本地内置资源。使用 CDN 时，点击「编辑环境配置」，填写 test 或 release 的 HTTPS 根目录，切换 environment 后保存并刷新。" :
                 $"启动时读取一次 {profile.Cdn}/CDNVersionConfig.json\n\n仅生成待分发文件，不会上传。");
        if (Adapter == "minigame")
            Log.Text += "\n\nAppID · " + (profile.AppId.Length == 0 ? "留空，导入后选择测试身份" : profile.AppId);
        Safe(() =>
        {
            string latest = ChannelId == "default" ? Path.Combine(Output, $"{Selected}-{Platform}.txt")
                : Path.Combine(Output, "channels", Selected, Platform, ChannelId + ".txt");
            if (!File.Exists(latest)) return;
            string id = File.ReadAllText(latest).Trim();
            if (Regex.IsMatch(id, @"^\d{8}-\d{6}-\d{6}$")) Summary(Path.Combine(Output, id), "上次成功");
        });
    }

    void Summary(string path, string prefix)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, "report.json")));
        var entry = doc.RootElement;
        if (entry.GetProperty("target").GetString() != Platform || entry.GetProperty("project").GetString() != Selected ||
            (entry.TryGetProperty("channel", out var id) ? id.GetString() : "default") != ChannelId)
            throw new IOException("产物记录与当前项目、平台或渠道不一致");
        Result.Text = $"{prefix}  ·  {entry.GetProperty("seconds")} 秒";
        if (Adapter != "windows")
            Result.Text += $"  ·  重建 {entry.GetProperty("rebuilt")}  ·  复用 {entry.GetProperty("reused")}";
        output = path;
        Preview.IsEnabled = Adapter == "browser" && File.Exists(Path.Combine(path, Platform, "index.html"));
        Open.IsEnabled = true;
    }

    async Task<bool> Run(bool check)
    {
        if (busy || active == null) return false;
        busy = true;
        StopPreview();
        if (!check) output = null;
        Actions.IsEnabled = Settings.IsEnabled = Open.IsEnabled = Preview.IsEnabled = false;
        Log.Clear();
        Result.Text = "";
        Status.Text = check ? "正在预检…" : "正在构建…";
        string? built = null;
        try
        {
            var info = Workspace.Python("-u", "Tools/package.py", "--project", Selected, "--target", Platform,
                                        "--channel", ChannelId, "--channel-hash", active.Digest);
            if (check) info.ArgumentList.Add("--check");
            if (Adapter != "windows")
            {
                foreach (var arg in new[] { "--mode", Mode.SelectedIndex == 0 ? "incremental" : "full",
                           "--pack-mib=" + Budget.Text.Trim(), "--cdn=" + Cdn.Text.Trim() })
                    info.ArgumentList.Add(arg);
            }
            using var process = Process.Start(info) ?? throw new IOException("无法启动 Python");
            async Task Read(StreamReader stream)
            {
                while (await stream.ReadLineAsync() is string line)
                {
                    if (line.StartsWith("DDOVE_OUTPUT=")) built = line["DDOVE_OUTPUT=".Length..];
                    if (line.StartsWith("DDOVE_CALLBACK ")) continue;
                    Log.AppendText(Regex.Replace(line, @"\x1b\[[0-9;]*m", "") + "\n");
                    if (Log.Text.Length > 80000) Log.Text = Log.Text[^60000..];
                    Log.ScrollToEnd();
                }
            }
            await Task.WhenAll(process.WaitForExitAsync(), Read(process.StandardOutput), Read(process.StandardError));
            if (process.ExitCode != 0) { Status.Text = "任务失败，请查看日志"; return false; }
            if (!check) Summary(built ?? throw new IOException("未收到产物目录"), "本次成功");
            Status.Text = check ? "预检通过" : "打包完成";
            return true;
        }
        catch (Exception ex)
        {
            Log.AppendText(ex.Message);
            Status.Text = "任务失败，请查看日志";
            return false;
        }
        finally
        {
            busy = false;
            Actions.IsEnabled = Settings.IsEnabled = true;
            Open.IsEnabled = output != null;
            Preview.IsEnabled = Adapter == "browser" && output != null && File.Exists(Path.Combine(output, Platform, "index.html"));
        }
    }

    internal async Task Check()
    {
        if (!await Run(true)) throw new Exception(Log.Text);
        Target.SelectedValue = "Douyin";
        Cdn.Text = "https://example.org/test";
        Budget.Text = "32";
        Target.SelectedValue = "WeChat";
        if (Cdn.Text != "" || Budget.Text != "16")
            throw new Exception("Platform settings must be isolated");
        Channel.SelectedValue = "qa";
        if (Budget.Text != "8" || ChannelId != "qa" || Cdn.Text != "") throw new Exception("Missing QA profile");
        Cdn.Text = "https://example.org/qa";
        Channel.SelectedValue = "default";
        if (Cdn.Text != "" || Budget.Text != "16") throw new Exception("Unexpected QA overrides");
        Channel.SelectedValue = "qa";
        await LoadCatalog(true);
        if (ChannelId != "qa" || Cdn.Text != "https://example.org/qa") throw new Exception("Lost channel draft");
        if (!await Run(true)) throw new Exception(Log.Text);
        Channel.SelectedValue = "default";
        Budget.Text = "-1";
        if (await Run(true)) throw new Exception("Invalid budget accepted");
        Budget.Text = "16";
        Target.SelectedValue = "WebGL";
        if (!await Run(false) || !Open.IsEnabled || !Preview.IsEnabled) throw new Exception(Log.Text);
        if (Directory.Exists(Path.Combine(output!, "WeChat")) || Directory.Exists(Path.Combine(output!, "Douyin")))
            throw new Exception("Unexpected build platform");
        try
        {
            using var http = new System.Net.Http.HttpClient();
            string url = await StartPreview();
            if (!(await http.GetStringAsync(url)).Contains("index.js") ||
                (await http.GetAsync(url + "report.json")).StatusCode != System.Net.HttpStatusCode.NotFound)
                throw new Exception("Preview must only serve the WebGL directory");
        }
        finally { StopPreview(); }
        foreach (var mode in new[] { Desktop.Appearance.Dark, Desktop.Appearance.Light })
        {
            Theme.Apply(mode, false);
            UpdateTheme();
            Root.Measure(new Size(940, 610));
            Root.Arrange(new Rect(0, 0, 940, 610));
            Root.UpdateLayout();
            var image = new RenderTargetBitmap(940, 610, 96, 96, PixelFormats.Pbgra32);
            image.Render(Root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(Output, $"panel-{mode}.png"));
            encoder.Save(file);
        }
    }
}
