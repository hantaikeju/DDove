using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace DDove.LubanEditor;

// Headless integration test. The fixture and all writes live in a fresh temporary directory.
internal static class Checks
{
    public static void Run(string report)
    {
        var tmp = Directory.CreateTempSubdirectory("DDoveLuban-");
        var demo = Directory.CreateDirectory(Path.Combine(tmp.FullName, "LubanDemo"));
        try
        {
            var config = Path.Combine(demo.FullName, "Config");
            var src = Path.Combine(Editor.Home, "Framework/Tests/Smoke/Luban/Config");
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(config, Path.GetRelativePath(src, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!); File.Copy(file, dst);
            }
            Directory.CreateDirectory(Path.Combine(demo.FullName, "Client"));
            File.WriteAllText(Path.Combine(demo.FullName, "Client/project.godot"), "config_version=5");
            Project Open() => new(config);
            var editor = new Editor(null);
            editor.LoadProject(demo.FullName, null, false);
            var table = editor.csv ?? throw new Exception("No table");
            var data = editor.project!.Inputs["TbMarker"];
            table[4, 2] = "中文, \"测试\"\n续行";
            editor.Save();
            Require(editor.csv![4, 2] == table[4, 2], "Quoted CSV");
            var fields = new Csv(data);
            try { fields.ToggleField(1, "id"); throw new Exception("Deleted index"); }
            catch (InvalidDataException) { }
            fields.ToggleField(2, "id");
            Require(!fields.Change().After.Contains("续行"), "Remove column");
            fields.ToggleField(2, "id");
            Require(fields.Change().After.Contains("续行") && !fields.Dirty, "Restore column");
            var external = new Csv(data);
            external[4, 2] = "ignored";
            File.AppendAllText(data, Environment.NewLine);
            try { FileChange.Apply(external.Change()); throw new Exception("Overwrote external edit"); }
            catch (IOException) { }
            File.Copy(Path.Combine(src, "Data/marker.csv"), data, true);
            Open().Create("TbDrop", "Drop", "");
            var drop = Open().Inputs["TbDrop"];
            var p = Open();
            Types.Add(p, "demo.Quality", false, true, [["Rare", "2", "稀有"]], "", false);
            Types.Add(Open(), "Kind", false, false, [["Ore", "1", "矿石"]], "", false);
            Types.Add(Open(), "Reward", true, false, [["itemId", "int#ref=TbMarker", "编号"], ["count", "int", "数量"]], ":", false);
            Types.Add(Open(), "demo.Point", true, true, [["x", "int", ""], ["y", "int", ""]], ":", false);
            p = Open();
            Require(p.Types.Contains("demo.Quality") && p.Types.Contains("Kind") && p.Keys["TbMarker"] == "int", "Schema");
            editor.LoadProject(demo.FullName, drop, false);
            var csv = editor.csv!;
            csv.Field(2, "marker", Types.Ref("int", "TbMarker", false, false, ""), "", "标记");
            csv.Field(3, "refs", Types.Ref("int", "TbMarker", true, true, "|"), "", "列表");
            csv.Field(4, "kind", "Kind", "", "分类");
            csv.Field(5, "quality", "demo.Quality", "", "品质");
            csv.Field(6, "award", "Reward", "", "奖励");
            csv.Field(7, "position", "demo.Point", "", "坐标");
            csv.Add("", "1", "7", "7|0", "Ore", "Rare", "7:2", "2:5");
            editor.Save();
            CheckViews(editor);
            if (Environment.GetEnvironmentVariable("DDOVE_EDITOR_PREVIEW") is string preview)
                Preview(editor, preview);
            editor.Hide();
            void Export(bool check, bool full, bool ok)
            {
                var r = Editor.Generate(demo.FullName, "both", check, full).GetAwaiter().GetResult();
                Require((r.Exit == 0) == ok, File.ReadAllText(drop) + r.Log);
                if (!ok) Require(r.Log.Contains("9999"), r.Log);
            }
            var output = Path.Combine(demo.FullName, "Client/Assets/Config/Tables.tres");
            Export(true, false, true); Require(!File.Exists(output), "Validation wrote data");
            Export(false, true, true); var stamp = File.GetLastWriteTimeUtc(output);
            Export(false, false, true); Require(File.GetLastWriteTimeUtc(output) == stamp, "Incremental rewrite");
            var content = File.ReadAllBytes(output);
            editor.csv![4, 2] = "9999"; editor.Save();
            Export(false, false, false); Require(File.ReadAllBytes(output).SequenceEqual(content), "Failed export changed outputs");
            File.WriteAllText(report, "DDOVE_LUBAN_EDITOR_OK " + Environment.Version);
        }
        catch (Exception e) { File.WriteAllText(report, e.ToString()); throw; }
        finally { tmp.Delete(true); }
    }
    static void CheckViews(Editor editor)
    {
        editor.WindowStartupLocation = WindowStartupLocation.Manual;
        editor.Top = editor.Left = -8000;
        editor.ShowActivated = editor.ShowInTaskbar = false;
        editor.Show();
        editor.UpdateLayout();
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        double width = editor.Width;
        editor.Width = 805;
        editor.UpdateLayout();
        Require(!editor.Aside.IsVisible && editor.CompactTheme.IsVisible, "Compact toolbar");
        Click(editor.Sidebar);
        Require(editor.Shade.IsVisible && editor.Aside.IsVisible, "Narrow navigator");
        Click(editor.CloseAside);
        Require(!editor.Shade.IsVisible && !editor.Aside.IsVisible, "Dismiss navigator");
        editor.Width = width;
        editor.UpdateLayout();
        Require(editor.Aside.IsVisible && editor.ThemeButton.IsVisible, "Restore navigator");
        CheckForm(editor);
        var grid = editor.Sheet;
        Require(grid.Items.Count == 1 && grid.Columns.Count == 8, "Data grid shape");
        grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[2]);
        grid.UpdateLayout();
        Require(grid.BeginEdit(), "Enter cell edit mode");
        grid.UpdateLayout();
        var box = grid.Columns[2].GetCellContent(grid.Items[0]) as TextBox ?? throw new Exception("No editor");
        box.Text = "77";
        editor.ViewAs(Editor.View.Fields);
        Require(editor.csv![4, 2] == "77" && grid.Items.Count == 7, "Commit before switching");
        editor.Switch(Appearance.Light, false);
        Require(editor.csv.Dirty && !Theme.Dark, "Theme change kept edit");
        editor.Switch(Appearance.Dark, false);
        editor.Search.Text = "Marker";
        Require(editor.Tables.Children.OfType<Button>().Count(b => b.Visibility == Visibility.Visible) == 1, "Filter");
        editor.Search.Clear();
        editor.ViewAs(Editor.View.Raw);
        Require(grid.Items.Count == 5 && grid.Columns.Count == 9, "Raw view");
        editor.PasteBlock(4, 2, "7\t7|0");
        editor.Save();
        editor.ViewAs(Editor.View.Data);
        Require(editor.csv![4, 2] == "7" && editor.csv[4, 3] == "7|0" && !editor.csv.Dirty, "Paste and save");
        editor.Mode.SelectedIndex = 1; editor.Target.SelectedIndex = 2;
        Require(editor.Target.Text.Contains("服务端") && editor.Mode.Text.Contains("全量"), "Export selectors");
        editor.Mode.SelectedIndex = 0; editor.Target.SelectedIndex = 0;
    }
    static void CheckForm(Editor editor)
    {
        var project = editor.project!;
        var file = editor.active!;
        foreach (var (source, expected) in new[] {
            ("int#ref=TbMarker",1), ("(list#sep=|),(int#ref=TbMarker?)",3),
            ("int#(ref=TbMarker?,TbDrop?)",1), ("(list#sep=:),demo.Point",2),
            ("(set#sep=|),int",4), ("map,string,Kind",5),
            ("int#(ref=TbMarker,TbDrop?)",0), ("(list#sep=|),(int#ref=TbMarker#tag=x)",0) })
        {
            var sheet = new Csv(file);
            int header = sheet.Header("##type");
            sheet[header, 3] = source;
            var dialog = SheetDialog.FieldForm(project, sheet, 3, editor);
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Top = dialog.Left = -8000;
            dialog.ShowActivated = dialog.ShowInTaskbar = false;
            dialog.Show();
            dialog.UpdateLayout();
            T Input<T>(string label) where T : Control => Descendants(dialog).OfType<T>()
                .Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == label);
            var mode = Input<ComboBox>("生成方式");
            Require(mode.SelectedIndex == expected && Input<TextBox>("Luban 类型").Text == source, "Restore " + source);
            dialog.Submit!();
            Require(sheet[header, 3] == source, "Preserve " + source);
            if (expected == 3)
            {
                Input<TextBox>("元素分隔符").Text = ":";
                dialog.Submit();
                Require(sheet[header, 3] == "(list#sep=:),(int#ref=TbMarker?)", "Change list separator");
                mode.SelectedIndex = 0;
                Input<ComboBox>("值类型").SelectedItem = "long";
                dialog.Submit();
                Require(sheet[header, 3] == "long", "Change type");
            }
            dialog.Close();
        }
        var original = File.ReadAllBytes(file);
        var current = editor.csv;
        try
        {
            File.WriteAllText(file, "\"unclosed");
            editor.LoadProject(project.Root, file, false);
            throw new Exception("Loaded broken CSV");
        }
        catch (InvalidDataException) { Require(editor.project == project && editor.csv == current, "Project switch atomicity"); }
        finally { File.WriteAllBytes(file, original); }
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    static void Preview(Editor editor, string file)
    {
        void Shot(Window window, string suffix)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var visual = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var dest = File.Create(Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + suffix + ".png"));
            png.Save(dest);
        }
        Shot(editor, "");
        editor.ViewAs(Editor.View.Fields);
        Shot(editor, "-fields");
        editor.Switch(Appearance.Light, false);
        editor.ViewAs(Editor.View.Data);
        Shot(editor, "-light");
        var d = SheetDialog.FieldForm(editor.project!, editor.csv!, 3, editor);
        d.WindowStartupLocation = WindowStartupLocation.Manual;
        d.Top = d.Left = -8000;
        d.ShowActivated = d.ShowInTaskbar = false;
        d.Show();
        Shot(d, "-field");
        d.Close();
        editor.Width = 805; editor.Height = 552;
        editor.ViewAs(Editor.View.Raw);
        Shot(editor, "-small");
        if (Environment.GetEnvironmentVariable("DDOVE_PREVIEW_PROJECT") is string project)
        {
            var preview = new Editor(null)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Top = -8000,
                Left = -8000,
                ShowActivated = false,
                ShowInTaskbar = false
            };
            preview.LoadProject(project, null, false);
            preview.Show();
            Shot(preview, "-project-light");
            preview.Switch(Appearance.Dark, false);
            Shot(preview, "-project-dark");
            preview.Close();
        }
    }
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
}
