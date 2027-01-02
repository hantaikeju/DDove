using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DDove.Versions;

internal static class Checks
{
    public static async Task Run(Manager window, string report)
    {
        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        async Task Shot(string suffix)
        {
            window.UpdateLayout();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var view = window.Root;
            var image = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var dest = File.Create(Path.Combine(Path.GetDirectoryName(report)!, $"versions-{suffix}.png"));
            png.Save(dest);
        }
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Top = window.Left = -8000;
        window.ShowActivated = window.ShowInTaskbar = false;
        window.Show();
        string fixture = Environment.GetEnvironmentVariable("DDOVE_PREVIEW_PROJECT") ?? "Framework/Tests/Smoke/Godot";
        await window.Initialize([fixture]);
        Require(window.Sample.Items.Count == 4, "Samples");
        Require(window.Arguments("editor").Last().EndsWith("project.godot"), "Editor project");
        await Shot("dark");
        foreach (var dev in new[] { "10", "11" })
            foreach (var release in new[] { "10", "11" })
            {
                (dev == "11" ? window.Dev11 : window.Dev10).IsChecked = true;
                (release == "11" ? window.Release11 : window.Release10).IsChecked = true;
                window.Sample.SelectedValue = "all";
                Require(window.Arguments("publish").SequenceEqual(
                    new[] { "publish", "--development", dev, "--release", release, "--sample", "all" }), "Version selection");
                Require(window.Notice.Text.Length > 0, "Profile notice");
            }
        Theme.Apply(Appearance.Light, false);
        window.UpdateTheme();
        await Shot("light");
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Shot("small");
        Require(!Theme.Dark && window.ThemeButton.Content.ToString() == "浅色", "Theme");
        window.Close();
        File.WriteAllText(report, "DDOVE_VERSIONS_OK " + Environment.Version);
    }
}
