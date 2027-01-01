using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using System.Windows.Controls.Primitives;

namespace DDove.LubanEditor;

internal partial class Editor : Window
{
    internal Project? project;
    internal Csv? csv;
    internal string? active;
    string? before;
    bool bom, busy, loading, collapsed;
    readonly List<string> targets = [];
    bool Dirty => csv?.Dirty == true || (before != null && Source.Text != before);
    bool IsTable => active != null && project?.IndexFields.ContainsKey(active) == true && csv != null;
    bool Structured => IsTable && csv!.Header("##var") >= 0 && csv.Header("##type") >= 0 && csv.Width > 1;
    static Visibility ShowIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    static void Colorize(FrameworkElement control, DependencyProperty property, string color) =>
        control.SetResourceReference(property, color);

    internal Editor(string? path)
    {
        InitializeComponent();
        Max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        Min.Click += (_, _) => WindowState = WindowState.Minimized;
        Exit.Click += (_, _) => Close();
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        Sidebar.Click += (_, _) => ToggleSide();
        SizeChanged += (_, _) => LayoutSide();
        Shade.MouseLeftButtonDown += (_, _) => LayoutSide();
        CloseAside.Click += (_, _) => LayoutSide();
        SheetHost.SizeChanged += (_, _) => SheetHost.Clip = new RectangleGeometry(new Rect(SheetHost.RenderSize), 13, 13);
        foreach (var b in new[] { ProjectButton, CompactProject, OpenFirst }) Hook(b, Browse);
        foreach (var b in new[] { ThemeButton, CompactTheme }) Hook(b, () => ThemeMenu(b));
        UpdateTheme();
        Hook(NewTable, () => Create(0));
        Hook(NewType, () => Menu(NewType, ("Enum", "新建枚举", () => Create(1)), ("Box", "新建 Bean", () => Create(2))));
        Hook(Reload, RefreshProject);
        Hook(External, OpenFile);
        Hook(SaveButton, Save);
        Hook(DataTab, () => ViewAs(View.Data));
        Hook(FieldTab, () => ViewAs(View.Fields));
        Hook(RawTab, () => ViewAs(View.Raw));
        Hook(More, () => Operations(More));
        Hook(AddFieldButton, () => EditField(true));
        Hook(EditFieldButton, () => EditField(false));
        Hook(AddRowButton, AddRow);
        Hook(FindButton, ShowFind);
        Hook(HideFind, () => Finder.Visibility = Visibility.Collapsed);
        Hook(FindNext, Find);
        Query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Safe(Find); }
            if (e.Key == Key.Escape) Finder.Visibility = Visibility.Collapsed;
        };
        Mode.ItemsSource = new[] { "增量导出", "全量导出" };
        Mode.SelectedIndex = 0;
        Hook(Validate, () => Export(true));
        Hook(Publish, () => Export(false));
        Hook(Logs, ToggleLog);
        Hook(CloseLog, ToggleLog);
        Status.MouseLeftButtonUp += (_, _) => ToggleLog();
        Search.TextChanged += (_, _) => Filter();
        Source.TextChanged += (_, _) => { if (!loading) State(); };
        Sheet.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (ParentOf<DataGridCell>(e.OriginalSource) is not { } cell) return;
            Sheet.CurrentCell = new DataGridCellInfo(cell);
            e.Handled = true;
            Safe(() => Operations(cell));
        };
        Sheet.MouseDoubleClick += (_, e) =>
        {
            var head = ParentOf<DataGridColumnHeader>(e.OriginalSource);
            if (head?.Column is { } col && IsTable && view != View.Fields && ColumnIndex(col) > 0)
            {
                e.Handled = true;
                Safe(() => EditField(false, ColumnIndex(col)));
            }
            else if (view == View.Fields && ParentOf<DataGridCell>(e.OriginalSource) != null)
            {
                e.Handled = true;
                Safe(() => EditField(false));
            }
        };
        PreviewKeyDown += Shortcuts;
        Closing += (_, e) => e.Cancel = busy || !LeaveFile();
        ContentArea.Visibility = Visibility.Collapsed;
        NewTable.IsEnabled = NewType.IsEnabled = Exports.IsEnabled = false;
        Loaded += (_, _) => Safe(() =>
        {
            if (project != null) return;
            if (path == null && File.Exists(Last)) path = File.ReadAllText(Last);
            if (path != null && Directory.Exists(path)) LoadProject(path);
        });
    }

    static T? ParentOf<T>(object? child) where T : DependencyObject
    {
        for (var item = child as DependencyObject; item is Visual; item = VisualTreeHelper.GetParent(item))
            if (item is T match) return match;
        return null;
    }
    void Hook(Button button, Action action) => button.Click += (_, _) => Safe(action);
    void Safe(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            Log(e.Message, true);
            Dialog.Notify(this, "操作未完成", e.Message);
        }
    }
    void LayoutSide()
    {
        bool show = !collapsed && ActualWidth >= 970;
        Shade.Visibility = CloseAside.Visibility = Visibility.Collapsed;
        Grid.SetColumnSpan(Aside, 1);
        Aside.Width = double.NaN;
        Aside.HorizontalAlignment = HorizontalAlignment.Stretch;
        SideWidth.Width = new GridLength(show ? 246 : 0);
        Aside.Visibility = ShowIf(show);
        CompactTheme.Visibility = CompactProject.Visibility = ShowIf(!show);
        Sidebar.ToolTip = show ? "收起侧栏  ·  Ctrl+B" : "展开侧栏  ·  Ctrl+B";
        if (ActualHeight < 625) Output.Height = 68;
        else Output.Height = 110;
    }
    void ToggleSide()
    {
        if (ActualWidth < 970)
        {
            // On a narrow display show the navigator over the table without shrinking its columns.
            if (Aside.Visibility == Visibility.Visible) { LayoutSide(); return; }
            Aside.Visibility = Visibility.Visible;
            Aside.Width = 246;
            Panel.SetZIndex(Aside, 5);
            Grid.SetColumnSpan(Aside, 2);
            Aside.HorizontalAlignment = HorizontalAlignment.Left;
            Shade.Visibility = CloseAside.Visibility = Visibility.Visible;
            Search.Focus();
            return;
        }
        collapsed = !collapsed;
        LayoutSide();
    }


    void Shortcuts(object sender, KeyEventArgs e)
    {
        if (busy) { e.Handled = true; return; }
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        Action? run = (ctrl, e.Key) switch
        {
            (true, Key.S) => Save,
            (true, Key.O) => Browse,
            (true, Key.B) => ToggleSide,
            (true, Key.K) => () => { if (!Aside.IsVisible) ToggleSide(); Search.Focus(); Search.SelectAll(); }
            ,
            (true, Key.F) when csv != null => ShowFind,
            (true, Key.V) when Sheet.IsKeyboardFocusWithin && e.OriginalSource is not TextBox => Paste,
            (false, Key.F5) => RefreshProject,
            (false, Key.Escape) when Aside.ActualWidth > 0 && SideWidth.Width.Value == 0 => LayoutSide,
            _ => null
        };
        if (run != null) { e.Handled = true; Safe(run); }
    }

    void Menu(FrameworkElement anchor, params (string Icon, string Text, Action Run)[] entries)
    {
        var buttons = new StackPanel();
        KeyboardNavigation.SetTabNavigation(buttons, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(buttons, KeyboardNavigationMode.Cycle);
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = anchor == ThemeButton ? PlacementMode.Top : PlacementMode.Bottom,
            AllowsTransparency = true,
            StaysOpen = false,
            VerticalOffset = anchor == ThemeButton ? -4 : 4,
            Child = new Border
            {
                Child = buttons,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5),
                MinWidth = 174
            }
        };
        var frame = (Border)popup.Child;
        Colorize(frame, Border.BackgroundProperty, "Panel");
        Colorize(frame, Border.BorderBrushProperty, "Line");
        foreach (var entry in entries)
        {
            var b = new Button { Tag = entry.Icon, Content = entry.Text, Style = (Style)FindResource("Nav") };
            b.Click += (_, _) => { popup.IsOpen = false; Safe(entry.Run); };
            buttons.Children.Add(b);
        }
        buttons.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
            anchor.Focus();
        };
        popup.Opened += (_, _) => buttons.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        popup.IsOpen = true;
    }
    void ThemeMenu(Button sender) => Menu(sender, ("Moon", "深色", () => Switch(Appearance.Dark)),
        ("Sun", "浅色", () => Switch(Appearance.Light)), ("Monitor", "跟随系统", () => Switch(Appearance.System)));
    internal void Switch(Appearance mode, bool save = true)
    {
        App.Apply(mode, save);
        UpdateTheme();
    }
    void UpdateTheme()
    {
        ThemeText.Text = App.Mode switch { Appearance.Dark => "深色", Appearance.Light => "浅色", _ => "跟随系统" };
        ThemeIcon.Kind = App.Mode switch { Appearance.Dark => "Moon", Appearance.Light => "Sun", _ => "Monitor" };
        CompactTheme.Tag = ThemeIcon.Kind;
    }
    void Log(string message, bool error = false, string? detail = null)
    {
        Status.Text = message;
        Status.ToolTip = message;
        Colorize(Status, TextBlock.ForegroundProperty, error ? "Danger" : "Dim");
        Output.Text = detail ?? message;
        Output.ScrollToEnd();
        if (error) LogPanel.Visibility = Visibility.Visible;
    }
    void ToggleLog() => LogPanel.Visibility = ShowIf(LogPanel.Visibility != Visibility.Visible);

    void Browse()
    {
        var f = new OpenFolderDialog { Title = "选择游戏工程或 Config 目录", InitialDirectory = project?.Root ?? Home };
        if (f.ShowDialog(this) == true && LeaveFile()) { LoadProject(f.FolderName); LayoutSide(); }
    }
    void RefreshProject()
    {
        if (project != null && LeaveFile()) LoadProject(project.Root, active);
    }
    void OpenFile()
    {
        if (active == null || !File.Exists(active)) return;
        if (!new[] { ".csv", ".xml", ".xlsx", ".json", ".conf", ".txt", ".xls" }.Contains(Path.GetExtension(active).ToLowerInvariant()))
            throw new InvalidDataException("仅支持打开表格和定义文件");
        Process.Start(new ProcessStartInfo(active) { UseShellExecute = true });
    }
    bool LeaveFile()
    {
        if (!Commit()) return false;
        if (!Dirty) return true;
        var answer = Dialog.Ask(this, "保存未完成的修改？", Path.GetFileName(active) + " 有尚未保存的内容。", "保存", true);
        if (answer == false) return true;
        if (answer == null) return false;
        Safe(Save);
        return !Dirty;
    }

    void AddFile(StackPanel list, string label, string file, string icon)
    {
        var name = new TextBlock { Text = label, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
        var b = new Button
        {
            Content = name,
            Tag = icon,
            Style = (Style)FindResource("Nav"),
            DataContext = file,
            ToolTip = Path.GetRelativePath(project!.Config, file)
        };
        Hook(b, () =>
        {
            if (file != active && LeaveFile()) LoadFile(file);
            if (SideWidth.Width.Value == 0) LayoutSide();
        });
        list.Children.Add(b);
    }
    IEnumerable<Button> Files => Tables.Children.Cast<Button>().Concat(Definitions.Children.Cast<Button>());
    internal void Filter()
    {
        var word = Search.Text.Trim();
        SearchHint.Visibility = ShowIf(word.Length == 0);
        bool any = false;
        foreach (var b in Files)
        {
            bool match = ((TextBlock)b.Content).Text.Contains(word, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName((string)b.DataContext).Contains(word, StringComparison.OrdinalIgnoreCase);
            b.Visibility = ShowIf(match);
            any |= match;
        }
        NoResults.Visibility = ShowIf(!any && word.Length > 0);
    }

    internal void LoadProject(string root, string? preferred = null, bool remember = true)
    {
        var p = new Project(root);
        var all = p.Inputs.Values.Concat(p.Schemas).Append(p.Conf);
        var first = all.FirstOrDefault(f => f == preferred && File.Exists(f)) ?? all.First(File.Exists);
        var document = ReadFile(first);
        var previous = project?.Root == p.Root && Target.SelectedIndex >= 0 ? targets[Target.SelectedIndex] : "";
        project = p;
        ProjectName.Text = Path.GetFileName(p.Root);
        ProjectButton.ToolTip = p.Root + "   ·   Ctrl+O";
        Tables.Children.Clear(); Definitions.Children.Clear();
        Search.Clear();
        foreach (var (name, file) in p.Inputs) AddFile(Tables, name, file, "Table");
        TablesLabel.Text = "数据表   " + p.Inputs.Count;
        foreach (var file in p.Schemas)
        {
            string icon = Path.GetFileName(file) switch
            {
                "__enums__.csv" => "Enum",
                "__beans__.csv" => "Box",
                "__tables__.csv" => "Layers",
                _ => file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "Code" : "File"
            };
            AddFile(Definitions, Path.GetFileName(file), file, icon);
        }
        AddFile(Definitions, "luban.conf", p.Conf, "Braces");
        targets.Clear(); Target.Items.Clear();
        foreach (var t in p.Targets) { targets.Add(t); Target.Items.Add(t == "client" ? "客户端" : "服务端"); }
        if (targets.Count == 2) { targets.Add("both"); Target.Items.Add("客户端 + 服务端"); }
        if (targets.Count > 0) Target.SelectedIndex = Math.Max(0, targets.IndexOf(previous));
        Exports.IsEnabled = targets.Count > 0;
        NewTable.IsEnabled = NewType.IsEnabled = true;
        ShowDocument(document, false);
        if (remember) { Directory.CreateDirectory(Path.GetDirectoryName(Last)!); File.WriteAllText(Last, p.Root); }
        Log(p.Warnings.Count > 0 ? p.Warnings[0] : "就绪", p.Warnings.Count > 0,
            p.Warnings.Count > 0 ? string.Join(Environment.NewLine, p.Warnings) : p.Root);
    }
    internal void LoadFile(string file, bool preserve = false) => ShowDocument(ReadFile(file), preserve);
    record Document(string FileName, Csv? Table, string? Source, bool HasBom);
    static Document ReadFile(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        var table = ext == ".csv" ? new Csv(file) : null;
        var editable = ext is ".xml" or ".json" or ".conf" or ".txt";
        string? text = editable ? File.ReadAllText(file, FileChange.Strict) : null;
        return new Document(file, table, text, editable && FileChange.HasBom(file));
    }
    void ShowDocument(Document document, bool preserve)
    {
        var (file, table, text, hasBom) = document;
        bool editable = text != null;
        loading = true;
        try
        {
            before = text;
            active = file;
            csv = table;
            bom = hasBom;
            Welcome.Visibility = Visibility.Collapsed;
            ContentArea.Visibility = Visibility.Visible;
            foreach (var b in Files)
            {
                bool selected = (string)b.DataContext == file;
                Colorize(b, BackgroundProperty, selected ? "Hover" : "Side");
                Colorize(b, ForegroundProperty, selected && IsTable ? "Mint" : selected ? "Text" : "Sub");
                b.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            }
            var name = project!.Inputs.FirstOrDefault(p => p.Value == file).Key ?? Path.GetFileName(file);
            Heading.Text = name;
            Crumbs.Text = "Config    /    " + Path.GetRelativePath(project.Config, file).Replace("\\", "    /    ");
            Crumbs.ToolTip = file;
            Source.Text = editable ? text! : table == null ? "请使用「打开源文件」在外部应用中维护。" : "";
            Source.IsReadOnly = !editable;
            Source.Visibility = ShowIf(table == null);
            Sheet.Visibility = Toolbar.Visibility = ShowIf(table != null);
            Tabs.Visibility = ShowIf(Structured);
            if (!preserve) { Finder.Visibility = Visibility.Collapsed; Query.Clear(); }
            view = Structured ? (preserve ? view : View.Data) : View.Raw;
            RefreshGrid();
        }
        finally { loading = false; }
        State();
    }

    void State()
    {
        if (active == null || loading) return;
        Edited.Text = Dirty ? "未保存" : Source.IsReadOnly && csv == null ? "只读" : "已保存";
        Colorize(Dot, System.Windows.Shapes.Shape.FillProperty, Dirty ? "Amber" : "Mint");
        SaveButton.IsEnabled = csv != null || !Source.IsReadOnly;
        Title = (Dirty ? "* " : "") + Heading.Text + "  ·  " + ProjectName.Text + "  —  Luban Editor";
        CountLabel.Text = csv == null ? Path.GetExtension(active).TrimStart('.').ToUpperInvariant()
            : Structured ? $"{Math.Max(0, csv.Count - dataStart):N0} 条记录    ·    {csv.Width - 1} 个字段"
            : $"{csv.Count:N0} 行    ·    {csv.Width} 列";
    }
    internal void Save()
    {
        if (!Commit() || active == null || !Dirty) return;
        var file = active;
        if (csv != null) FileChange.Apply(csv.Change());
        else if (before != null)
        {
            if (file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) XDocument.Parse(Source.Text);
            if (file.EndsWith(".conf", StringComparison.OrdinalIgnoreCase))
                using (JsonDocument.Parse(Source.Text, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                })) { }
            FileChange.Apply(new FileChange(file, before, Source.Text, bom));
        }
        int row = Sheet.Items.IndexOf(Sheet.CurrentItem), col = Sheet.CurrentColumn?.DisplayIndex ?? -1;
        LoadFile(file, true);
        Select(row, col, false);
        Log("已保存 " + Path.GetFileName(file));
    }
    void Create(int kind)
    {
        if (project == null || !LeaveFile()) return;
        var p = new Project(project.Root);
        var created = kind == 0 ? SheetDialog.Table(p, this) : SheetDialog.Definition(p, kind == 2, this);
        if (created != null) { LoadProject(p.Root, created); LayoutSide(); }
    }
    async void Export(bool validate)
    {
        if (project == null || Target.SelectedIndex < 0 || busy) return;
        if (!Commit() || Dirty) { Log("请先保存修改", true, "保存源文件后再校验或导出。"); return; }
        if (!validate && Dialog.Ask(this, "导出配置？",
            $"{Target.Text} · {Mode.Text}\n生成文件中的手工修改将被覆盖。", "导出") != true) return;
        busy = true;
        Spinner.Visibility = Visibility.Visible;
        Log(validate ? "正在校验…" : "正在导出…");
        try
        {
            var result = await Generate(project.Root, targets[Target.SelectedIndex], validate, Mode.SelectedIndex == 1);
            Log(result.Exit != 0 ? "操作失败" : validate ? "校验通过" : "导出完成", result.Exit != 0, result.Log);
        }
        catch (Exception e) { Log("无法完成操作", true, e.Message); }
        finally { Spinner.Visibility = Visibility.Collapsed; busy = false; }
    }
}
