using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDove.Setup
{
    internal class App
    {
        readonly Dictionary<string, string> labels = new Dictionary<string, string> {
            {"python","Python 3"}, {"node","Node.js"}, {"git","Git 与运行库"},
            {"net10","游戏开发与发布"}, {"net11","桌面工具"}, {"godot","Godot 编辑器"},
            {"luban","Luban CLI"}, {"release","原生编译 · 可选"}
        };
        readonly Dictionary<string, TextBlock[]> rows = new Dictionary<string, TextBlock[]>();
        readonly Window window;
        readonly bool preview;
        bool busy, ready;
        int count;

        T Get<T>(string name) where T:class => (T)window.FindName(name);

        App(bool snapshot)
        {
            preview = snapshot;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Setup.xaml"))
                window = (Window)XamlReader.Load(stream);
            string pref = Path.Combine(Bootstrap.Home, @"Environment\Local\desktop-appearance.txt");
            string mode = File.Exists(pref) ? File.ReadAllText(pref).Trim() : "Dark";
            if (mode == "Light" || (mode == "System" && Equals(1, Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1))))
            {
                foreach (var pair in new Dictionary<string,string> {{"Canvas","#FFFFFF"},{"Panel","#F6F6F7"},
                         {"Text","#202124"},{"Quiet","#60646D"},{"Line","#E0E2E6"},{"Mint","#087A60"},{"SetupIcon","#146AC1"},{"Danger","#B83829"}})
                    window.Resources[pair.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value));
            }
            foreach (var item in labels)
            {
                var grid = new Grid();
                foreach (int width in new[] {26,142,0,73})
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ?
                        new GridLength(1,GridUnitType.Star) : new GridLength(width) });
                var cells = new TextBlock[4];
                for (int i=0; i<4; i++)
                {
                    var t = cells[i] = new TextBlock { FontSize=i==1 ? 14 : 13, TextTrimming=TextTrimming.CharacterEllipsis };
                    if (i!=1) t.SetResourceReference(TextBlock.ForegroundProperty, "Quiet");
                    Grid.SetColumn(t,i);
                    grid.Children.Add(t);
                }
                cells[0].FontFamily = new FontFamily("Segoe MDL2 Assets");
                cells[1].Text = item.Value;
                cells[3].HorizontalAlignment = HorizontalAlignment.Right;
                rows[item.Key]=cells;
                var line=new Border { Child=grid, BorderThickness=new Thickness(0,0,0,item.Key=="release"?0:1) };
                line.SetResourceReference(Border.BorderBrushProperty, "Line");
                Get<Panel>("Rows").Children.Add(line);
            }
            Bootstrap.Update = (key,state,detail) => window.Dispatcher.BeginInvoke(new Action(() => Show(key,state,detail)));
            Get<DockPanel>("TitleArea").MouseLeftButtonDown += (_,e) => { if (e.OriginalSource is DockPanel || e.OriginalSource is TextBlock) window.DragMove(); };
            Get<Button>("Exit").Click += (_,e) => window.Close();
            Get<Button>("Min").Click += (_,e) => window.WindowState = WindowState.Minimized;
            Get<Button>("Log").Click += (_,e) => { if (File.Exists(Bootstrap.LogFile)) Process.Start("notepad.exe", "\"" + Bootstrap.LogFile + "\""); };
            Get<Button>("Next").Click += async (_,e) => {
                if (!ready) await Run();
                else
                {
                    var exe = Path.Combine(Bootstrap.Home, @"Launchers\OpenVersions.exe");
                    if (!File.Exists(exe)) { Get<TextBlock>("Status").Text="缺少 OpenVersions.exe"; return; }
                    Process.Start(exe);
                    window.Close();
                }
            };
            window.Closing += (_,e) => { if (busy) { e.Cancel=true; Get<TextBlock>("Status").Text="正在准备组件，可先最小化窗口"; } };
            if (preview) { window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-8000; window.Top=-8000; window.ShowInTaskbar=false; window.ShowActivated=false; }
            window.Loaded += async (_,e) => await Run();
        }

        void Show(string key,string state,string detail)
        {
            if (!rows.TryGetValue(key,out var cells)) return;
            bool waiting=state=="wait", running=state=="busy", ok=state=="ok", failed=state=="error";
            string color=ok?"Mint":failed?"Danger":"Quiet";
            cells[0].SetResourceReference(TextBlock.ForegroundProperty,color);
            cells[3].SetResourceReference(TextBlock.ForegroundProperty,color);
            cells[0].Text=ok?"\uE73E":failed?"\uE783":running?"\uE895":"\uEA3A";
            cells[2].Text=detail;
            cells[2].ToolTip=detail;
            cells[3].Text=ok?"就绪":failed?"需处理":running?"进行中":waiting?"等待":"可选";
            if (!waiting && !running) Get<ProgressBar>("Progress").Value=++count;
            if (running) Get<TextBlock>("Status").Text=labels[key]+"   ·   "+detail;
        }

        async Task Run()
        {
            busy=true; count=0;
            var next=Get<Button>("Next");
            next.IsEnabled=false; next.Content="准备中…";
            Get<ProgressBar>("Progress").Value=0;
            Get<TextBlock>("Heading").Text="准备开发环境";
            foreach(var key in labels.Keys) Show(key,"wait","");
            int code=await Task.Run(() => Bootstrap.Run(!preview));
            ready=code==0; busy=false;
            Get<TextBlock>("Heading").Text=ready?"开发环境已就绪":"环境准备未完成";
            Get<TextBlock>("Status").Text=ready?"可以打开版本管理，选择游戏工程。":"请查看日志，处理后重试。";
            next.Content=ready?"打开版本管理":"重新检查并安装"; next.IsEnabled=true;
            if (preview)
            {
                window.UpdateLayout();
                var bitmap = new RenderTargetBitmap(684,636,96,96,PixelFormats.Pbgra32);
                bitmap.Render(window);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var f=File.Create(Path.Combine(Bootstrap.Home,"Output","Setup.png"))) png.Save(f);
                Application.Current.Shutdown(code);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length==1 && (args[0]=="--check" || args[0]=="--install"))
                return Bootstrap.Run(args[0]=="--install");
            if (args.Length!=0 && (args.Length!=1 || args[0]!="--preview")) return 2;
            var app = new Application();
            return app.Run(new App(args.Length==1).window);
        }
    }
}
