namespace DDove.LubanEditor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.FirstOrDefault() == "--test";
        try
        {
            Theme.Initialize(test);
            if (test)
            {
                if (e.Args.Length != 2) throw new ArgumentException("Expected test report path");
                Checks.Run(e.Args[1]);
                Shutdown(0);
                return;
            }
            var editor = new Editor(e.Args.FirstOrDefault());
            MainWindow = editor;
            editor.Activated += (_, _) => editor.ReloadTheme();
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
}
