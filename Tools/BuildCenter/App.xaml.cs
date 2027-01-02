using DDove.Desktop;
using System.Windows;

namespace DDove.BuildCenter;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.SequenceEqual(new[] { "--test" });
        try
        {
            Theme.Initialize(test);
            var window = new Center(test);
            MainWindow = window;
            await window.LoadCatalog();
            if (test)
            {
                await window.Check();
                Shutdown(0);
                return;
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        catch (Exception ex)
        {
            if (test) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message, "打包中心启动失败");
            Shutdown(1);
        }
    }
}
