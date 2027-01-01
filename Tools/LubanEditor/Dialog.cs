using System.Windows.Shell;
namespace DDove.LubanEditor;

internal class Dialog : Window
{
    protected readonly StackPanel Body = new();
    readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
    readonly Button ok;
    bool? answer;
    internal Action? Submit;

    internal Dialog(Window owner, string title, string accept, int width = 470)
    {
        Owner = owner;
        Title = title;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = width;
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        Style = (Style)FindResource("Surface");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 54,
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });
        var host = new DockPanel { Margin = new Thickness(24, 19, 24, 22) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var close = new Button { Tag = "Close", Style = (Style)FindResource("Tool"), ToolTip = "关闭" };
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(header, Dock.Top);
        host.Children.Add(header);
        actions.Margin = new Thickness(0, 20, 0, 0);
        DockPanel.SetDock(actions, Dock.Bottom);
        host.Children.Add(actions);
        error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        DockPanel.SetDock(error, Dock.Bottom); host.Children.Add(error);
        host.Children.Add(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var frame = new Border { Child = host };
        frame.SetResourceReference(Border.BackgroundProperty, "Canvas");
        Content = frame;
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        actions.Children.Add(cancel);
        ok = new Button { Content = accept, Style = (Style)FindResource("Solid"), MinWidth = 78 };
        ok.Click += (_, _) =>
        {
            try { Submit?.Invoke(); answer = true; Close(); }
            catch (Exception ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
        };
        actions.Children.Add(ok);
    }
    protected bool Run() { ShowDialog(); return answer == true; }
    protected TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Sub"); Body.Children.Add(note);
        return note;
    }
    internal static bool? Ask(Window owner, string title, string detail, string accept, bool discard = false)
    {
        var d = new Dialog(owner, title, accept);
        d.Note(detail);
        if (discard)
        {
            var ignore = new Button { Content = "不保存", Margin = new Thickness(0, 0, 8, 0) };
            ignore.SetResourceReference(ForegroundProperty, "Danger");
            ignore.Click += (_, _) => { d.answer = false; d.Close(); };
            d.actions.Children.Insert(0, ignore);
        }
        d.Run();
        return d.answer;
    }
    internal static void Notify(Window owner, string title, string message)
    {
        var dialog = new Dialog(owner, title, "知道了");
        dialog.actions.Children.RemoveAt(0);
        dialog.Note(message);
        dialog.Run();
    }
}

internal sealed class SheetDialog : Dialog
{
    readonly Dictionary<Control, Grid> rows = new();

    internal SheetDialog(Window owner, string title, string accept) : base(owner, title, accept, 566) { }
    T Item<T>(string label, T field) where T : Control
    {
        var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
        row.Children.Add(caption);
        Grid.SetColumn(field, 1);
        row.Children.Add(field);
        Body.Children.Add(row);
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        rows[field] = row;
        return field;
    }
    TextBox Input(string name, string text = "") => Item(name, new TextBox { Text = text, Height = 36 });
    ComboBox Choose(string name, IEnumerable<string> choices, string initial = "", bool editable = false)
    {
        var c = Item(name, new ComboBox { IsEditable = editable, ItemsSource = choices.ToArray(), IsTextSearchEnabled = !editable });
        if (initial != "" && !c.Items.Contains(initial) && editable) c.Text = initial;
        else if (c.Items.Count > 0) c.SelectedIndex = Math.Max(0, c.Items.IndexOf(initial));
        return c;
    }
    CheckBox Check(string name, string text)
    {
        var c = Item(name, new CheckBox { Content = text, VerticalContentAlignment = VerticalAlignment.Center, Height = 30 });
        c.SetResourceReference(ForegroundProperty, "Text");
        return c;
    }
    void Display(Control field, bool show) => rows[field].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    public static string? Table(Project p, Window owner)
    {
        var d = new SheetDialog(owner, "新建数据表", "创建");
        var name = d.Input("表名", "TbItem");
        var row = d.Input("行类型", "Item");
        var group = d.Choose("分组", new[] { "" }.Concat(p.Groups));
        d.Note("默认主键为 id（int），空分组使用工程默认设置。");
        d.Submit = () => p.Create(name.Text.Trim(), row.Text.Trim(), group.Text);
        return d.Run() ? p.Resolve(p.Data, row.Text.Trim() + ".csv") : null;
    }

    internal static SheetDialog FieldForm(Project p, Csv csv, int col, Window owner)
    {
        var d = new SheetDialog(owner, col == csv.Width ? "添加字段" : "编辑字段", "确定");
        string Get(string k) => csv.Header(k) is int i && i >= 0 ? csv[i, col] : "";
        var name = d.Input("字段名", Get("##var"));
        var comment = d.Input("说明", Get("##"));
        var group = d.Choose("分组", new[] { "" }.Concat(p.Groups), Get("##group"), true);
        var mode = d.Choose("生成方式", ["直接填写类型", "引用表", "列表", "引用列表", "集合 Set", "字典 Map"]);
        var types = new[] { "int", "string", "long", "float", "double", "bool", "byte", "short", "int?" }.Concat(p.Types.Order()).ToArray();
        string initial = Get("##type") is { Length: > 0 } t ? t : "int";
        var spec = Types.Describe(initial);
        mode.SelectedIndex = spec.Mode;
        var type = d.Choose("值类型", types, spec.Value, true);
        var target = d.Choose("引用目标", p.Keys.Keys.Order(), spec.Target, true);
        var key = d.Choose("字典键", ["int", "string", "long"], spec.Key, true);
        var sep = d.Input("元素分隔符", spec.Separator);
        var optional = d.Check("可选引用", "允许默认值，多表目标用英文逗号分隔");
        optional.IsChecked = spec.Optional;
        var expr = d.Input("Luban 类型", initial);
        expr.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        expr.SetResourceReference(ForegroundProperty, "Mint");
        void Sync(object? sender, RoutedEventArgs args)
        {
            int m = mode.SelectedIndex;
            bool reference = m is 1 or 3;
            d.Display(target, reference); d.Display(optional, reference);
            d.Display(sep, m is 2 or 3 or 4); d.Display(key, m == 5);
            expr.IsReadOnly = m != 0;
            if (!d.IsLoaded) return;
            if (reference && (sender == target || sender == mode) && p.Keys.TryGetValue(target.Text, out var id) && type.Text != id) type.Text = id;
            if (m == 0 && sender != type) return;
            try
            {
                expr.Text = m switch
                {
                    1 or 3 => Types.Ref(type.Text, target.Text, optional.IsChecked == true, m == 3, sep.Text),
                    2 or 4 => $"({(m == 2 ? "list" : "set")}#sep={sep.Text}),{type.Text}",
                    5 => "map," + key.Text + "," + type.Text,
                    _ => type.Text
                };
            }
            catch (InvalidDataException) { expr.Text = ""; }
        }
        mode.SelectionChanged += Sync;
        foreach (var box in new[] { type, target, key })
            box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler(Sync));
        sep.TextChanged += Sync;
        optional.Click += Sync;
        Sync(null, new RoutedEventArgs());
        d.Submit = () => csv.Field(col, name.Text.Trim(), expr.Text == initial ? initial : expr.Text.Trim(), group.Text.Trim(), comment.Text);
        return d;
    }
    internal static bool Field(Project p, Csv csv, int col, Window owner) => FieldForm(p, csv, col, owner).Run();

    public sealed class Member
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
        public string Note { get; set; } = "";
    }
    public static string? Definition(Project p, bool bean, Window owner)
    {
        var d = new SheetDialog(owner, bean ? "新建 Bean" : "新建枚举", "创建");
        var full = d.Input("类型全名", bean ? "common.Reward" : "item.Quality");
        var format = d.Choose("保存到", ["XML · Defines", "CSV · 定义表"]);
        var sep = bean ? d.Input("字段分隔符", ":") : null;
        var flags = bean ? null : d.Check("位枚举", "Flags");
        var members = new System.Collections.ObjectModel.ObservableCollection<Member> { new() };
        var grid = new DataGrid
        {
            Height = 190,
            ItemsSource = members,
            CanUserAddRows = true,
            Margin = new Thickness(0, 12, 0, 6),
            BorderThickness = new Thickness(1)
        };
        grid.SetResourceReference(BorderBrushProperty, "Line");
        foreach (var (title, property) in new[] { ("成员名", "Name"), (bean ? "类型" : "固定值", "Value"), ("说明", "Note") })
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = title,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                Binding = new System.Windows.Data.Binding(property),
                ElementStyle = (Style)d.FindResource("CellLabel"),
                EditingElementStyle = (Style)d.FindResource("CellEdit")
            });
        d.Body.Children.Add(grid);
        var hint = d.Note("首次使用 XML 会将 Defines 加入 luban.conf。");
        format.SelectionChanged += (_, _) => hint.Text = format.SelectedIndex == 0
            ? "首次使用 XML 会将 Defines 加入 luban.conf。" : "写入 CSV 定义表，需要时会补齐范围标记。";
        string? created = null;
        d.Submit = () =>
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
                throw new InvalidDataException("请完成成员编辑");
            var data = members.Select(m => new[] { m.Name.Trim(), m.Value.Trim(), m.Note.Trim() })
                .Where(a => a.Any(s => s != "")).ToArray();
            string qualified = full.Text.Trim();
            bool xml = format.SelectedIndex == 0;
            Types.Add(p, qualified, bean, xml, data, sep?.Text ?? "", flags?.IsChecked ?? false);
            created = xml ? Path.Combine(p.XmlRoots.FirstOrDefault() ?? Path.Combine(p.Config, "Defines"), qualified + ".xml")
                : p.Schemas.Single(f => Path.GetFileName(f) == (bean ? "__beans__.csv" : "__enums__.csv"));
        };
        return d.Run() ? created : null;
    }
}
