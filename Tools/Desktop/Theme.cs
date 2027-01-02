using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DDove.Desktop;

public enum Appearance { Dark, Light, System }

public static class Theme
{
    static readonly string Setting = Path.Combine(Workspace.Home, ".local", "desktop-appearance.txt");
    static readonly string Legacy = Path.Combine(Workspace.Home, ".local", "luban-appearance.txt");
    public static Appearance Mode { get; private set; }
    public static bool Dark { get; private set; }
    public static string Label => Mode switch { Appearance.Dark => "深色", Appearance.Light => "浅色", _ => "跟随系统" };
    public static string Icon => Mode switch { Appearance.Dark => "Moon", Appearance.Light => "Sun", _ => "Monitor" };

    public static void Initialize(bool test)
    {
        Apply(test ? Appearance.Dark : Read(), false);
        if (test) return;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Application.Current.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }

    static Appearance Read()
    {
        var file = File.Exists(Setting) ? Setting : Legacy;
        try
        {
            if (File.Exists(file) && Enum.TryParse<Appearance>(File.ReadAllText(file).Trim(), out var mode)
                && Enum.IsDefined(mode)) return mode;
        }
        catch (IOException) { return Mode; }
        catch (UnauthorizedAccessException) { return Mode; }
        return Appearance.Dark;
    }

    public static void Reload()
    {
        var mode = Read();
        if (mode != Mode) Apply(mode, false);
    }

    static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (Mode == Appearance.System)
            Application.Current?.Dispatcher.InvokeAsync(() => Apply(Mode, false));
    }

    public static void Apply(Appearance mode, bool save = true)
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
            Application.Current.Resources[name] = brush;
        }
    }
}
