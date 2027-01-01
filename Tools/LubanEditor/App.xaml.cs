using Microsoft.Win32;

namespace DDove.LubanEditor;

internal enum Appearance { Dark, Light, System }

public partial class App : Application
{
    static readonly string Setting = Path.Combine(Editor.Home, ".local", "luban-appearance.txt");
    internal static Appearance Mode { get; private set; }
    internal static bool Dark { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.FirstOrDefault() == "--test";
        try
        {
            Appearance choice = Appearance.Dark;
            if (!test && File.Exists(Setting))
                Enum.TryParse(File.ReadAllText(Setting).Trim(), out choice);
            Apply(choice, false);
            if (test)
            {
                if (e.Args.Length != 2) throw new ArgumentException("Expected test report path");
                Checks.Run(e.Args[1]);
                Shutdown(0);
                return;
            }
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            MainWindow = new Editor(e.Args.FirstOrDefault());
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            if (test) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message, "Luban Editor · 启动失败");
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        base.OnExit(e);
    }

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (Mode == Appearance.System)
            Dispatcher.InvokeAsync(() => Apply(Mode, false));
    }

    internal static void Apply(Appearance mode, bool save = true)
    {
        if (save)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Setting)!);
            File.WriteAllText(Setting, mode.ToString());
        }
        Mode = mode;
        Dark = mode == Appearance.Dark || (mode == Appearance.System &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0);
        // These resources also reach popups, open dialogs and virtualized rows.
        var colors = new (string Name, string Night, string Day)[] {
            ("Canvas", "#1B1B1D", "#FFFFFF"), ("Side", "#141415", "#F6F6F7"),
            ("Panel", "#222224", "#FFFFFF"), ("Inset", "#28282B", "#F4F5F6"),
            ("Hover", "#303033", "#EDEEF0"), ("Chosen", "#37373A", "#E2E4E7"),
            ("Line", "#38383C", "#E1E2E5"), ("Rule", "#313134", "#EBECEE"),
            ("Text", "#F1F1F2", "#202124"), ("Sub", "#B9B9BF", "#51545A"),
            ("Dim", "#9E9EA7", "#6C7079"), ("Strong", "#F3F3F4", "#1D1D20"),
            ("OnStrong", "#19191B", "#FFFFFF"), ("StrongHover", "#DADADC", "#38383A"),
            ("Mint", "#75D9BF", "#087A60"), ("MintSoft", "#233E37", "#DFF4EC"),
            ("Purple", "#C7AEFF", "#7940B4"), ("Azure", "#93BFFF", "#255DB5"),
            ("Amber", "#EDBC78", "#99600D"), ("Danger", "#FF9897", "#B42C34"),
            ("DangerSoft", "#502A2E", "#FFE3E6"), ("Focus", "#32433F", "#D7F3EA")
        };
        foreach (var (name, night, day) in colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? night : day));
            brush.Freeze();
            Current.Resources[name] = brush;
        }
    }
}
