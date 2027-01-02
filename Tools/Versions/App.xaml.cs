global using System.IO;
global using System.Windows;
global using System.Windows.Controls;

namespace DDove.Versions;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.Length == 2 && e.Args[0] == "--test";
        try
        {
            Theme.Initialize(test);
            var window = new Manager();
            MainWindow = window;
            if (test)
            {
                await Checks.Run(window, e.Args[1]);
                Shutdown(0);
                return;
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
            await window.Initialize(e.Args);
        }
        catch (Exception ex)
        {
            if (test) File.WriteAllText(e.Args[1], ex.ToString());
            else MessageBox.Show(ex.Message, "DDove Hub · 启动失败");
            Shutdown(1);
        }
    }
}
