using System.Windows.Data;
using System.Windows.Controls.Primitives;

namespace DDove.LubanEditor;

internal partial class Editor
{
    internal enum View { Data, Fields, Raw }
    View view;
    int dataStart;
    int[] headerRows = [];
    readonly Dictionary<DataGridColumn, int> indices = [];

    // Cells bind directly into the CSV cache. Changing the view never rewrites the document.
    sealed class Entry(Editor owner, int row, bool fields)
    {
        public int Row => row;
        public bool Removed => fields ? owner.csv!.FieldDeleted(row) : owner.csv!.Deleted(row);
        public string this[int column]
        {
            get => fields ? owner.csv![owner.headerRows[column], row] : owner.csv![row, column];
            set
            {
                if (fields) return;
                owner.csv![row, column] = value ?? "";
                owner.State();
            }
        }
    }

    bool Commit() => Sheet.CommitEdit(DataGridEditingUnit.Cell, true) && Sheet.CommitEdit(DataGridEditingUnit.Row, true);
    internal void ViewAs(View next)
    {
        if (csv == null || !Structured || !Commit()) return;
        view = next;
        RefreshGrid();
    }
    void Tab(Button button, View kind)
    {
        Colorize(button, BackgroundProperty, view == kind ? "Chosen" : "Inset");
        Colorize(button, ForegroundProperty, view == kind ? "Text" : "Dim");
        button.FontWeight = view == kind ? FontWeights.SemiBold : FontWeights.Normal;
    }
    void RefreshGrid()
    {
        Sheet.ItemsSource = null;
        Sheet.FrozenColumnCount = 0;
        Sheet.Columns.Clear();
        indices.Clear();
        if (csv == null) return;
        dataStart = 0;
        while (dataStart < csv.Count && csv[dataStart, 0].StartsWith("##")) dataStart++;
        Tab(DataTab, View.Data); Tab(FieldTab, View.Fields); Tab(RawTab, View.Raw);
        AddRowButton.Visibility = ShowIf(view != View.Fields);
        EditFieldButton.Visibility = ShowIf(view == View.Fields);
        AddFieldButton.Visibility = ShowIf(IsTable);
        Sheet.IsReadOnly = view == View.Fields;
        var rowStyle = new Style(typeof(DataGridRow));
        var deleted = new DataTrigger { Binding = new Binding(nameof(Entry.Removed)), Value = true };
        deleted.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("DangerSoft")));
        rowStyle.Triggers.Add(deleted);
        Sheet.RowStyle = rowStyle;
        int varRow = csv.Header("##var"), typeRow = csv.Header("##type"), comment = csv.Header("##");
        DataGridTextColumn MakeColumn(object title, Binding binding, int index, double width, double min,
            bool readOnly, string tone = "Text")
        {
            var textStyle = new Style(typeof(TextBlock), (Style)FindResource("CellLabel"));
            textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(tone)));
            var col = new DataGridTextColumn
            {
                Header = title,
                IsReadOnly = readOnly,
                Binding = binding,
                ElementStyle = textStyle,
                EditingElementStyle = (Style)FindResource("CellEdit"),
                Width = width <= 0 ? new DataGridLength(min) : new DataGridLength(width, DataGridLengthUnitType.Star),
                MinWidth = min
            };
            if (view != View.Fields && index > 0 && csv.FieldDeleted(index))
            {
                var style = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
                style.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("DangerSoft")));
                col.CellStyle = style;
            }
            Sheet.Columns.Add(col);
            indices[col] = index;
            return col;
        }
        MakeColumn("#", new Binding(nameof(Entry.Row)) { Mode = BindingMode.OneWay, Converter = new RowNo(view == View.Fields ? 0 : view == View.Data ? 1 - dataStart : 1) },
            -1, 0, 55, true, "Dim");
        if (view == View.Fields)
        {
            var fields = new[] { ("字段名", varRow), ("Luban 类型", typeRow), ("分组", csv.Header("##group")), ("说明", comment) }
                .Where(pair => pair.Item2 >= 0).ToArray();
            headerRows = fields.Select(pair => pair.Item2).ToArray();
            for (int i = 0; i < fields.Length; i++)
                MakeColumn(fields[i].Item1, new Binding($"[{i}]") { Mode = BindingMode.OneWay },
                    i, i == 2 ? .6 : 1.3, i == 2 ? 80 : 150, true, i == 1 ? "Purple" : "Text");
        }
        else
        {
            var start = view == View.Data ? 1 : 0;
            for (int j = start; j < csv.Width; j++)
            {
                var label = j == 0 ? "标记" : varRow < 0 ? "" : csv[varRow, j];
                if (label == "") label = "列 " + (j + 1);
                var type = typeRow < 0 || j == 0 ? "" : csv[typeRow, j];
                bool key = project!.IndexFields.TryGetValue(active!, out var field) && label == field;
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    ToolTip =
                    label + (type == "" ? "" : "   ·   " + type) + (comment >= 0 && j > 0 ? "\n" + csv[comment, j] : "")
                };
                var glyph = new Glyph
                {
                    Kind = key ? "Key" : type is "int" or "long" or "float" or "double" ? "Hash" :
                    type == "string" ? "Type" : "Columns",
                    Margin = new Thickness(0, 0, 7, 0),
                    Width = 15,
                    Height = 15
                };
                Colorize(glyph, ForegroundProperty, key ? "Amber" : "Dim");
                panel.Children.Add(glyph);
                var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Colorize(text, TextBlock.ForegroundProperty, "Text");
                panel.Children.Add(text);
                if (type != "" && view == View.Data)
                {
                    var typeLabel = new TextBlock
                    {
                        Text = type.Split('#')[0].TrimStart('('),
                        FontSize = 12,
                        FontWeight = FontWeights.Normal,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(9, 1, 0, 0),
                        MaxWidth = 96,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    Colorize(typeLabel, TextBlock.ForegroundProperty, "Dim");
                    panel.Children.Add(typeLabel);
                }
                var typeWidth = view == View.Data && type != "" ? 14 + Math.Min(96, type.Split('#')[0].Length * 7) : 0;
                var min = Math.Clamp(label.Length * 8 + 53 + typeWidth, j == 0 ? 104 : 110, 340);
                MakeColumn(panel, new Binding($"[{j}]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                    j, j == 0 || key ? .65 : 1.4, min, false, j == 0 ? "Mint" : key ? "Sub" : "Text");
            }
        }
        Sheet.FrozenColumnCount = view == View.Raw && Sheet.Columns.Count > 2 ? 2 : 1;
        int first = view == View.Fields ? 1 : view == View.Data ? dataStart : 0;
        int end = view == View.Fields ? csv.Width : csv.Count;
        Sheet.ItemsSource = Enumerable.Range(first, Math.Max(0, end - first)).Select(r => new Entry(this, r, view == View.Fields)).ToList();
        State();
    }
    sealed class RowNo(int offset) : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => (int)value + offset;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    int ColumnIndex(DataGridColumn? column) => column == null ? -1 : indices.GetValueOrDefault(column, -1);
    int CurrentField => view == View.Fields ? (Sheet.CurrentItem as Entry)?.Row ?? -1 : ColumnIndex(Sheet.CurrentColumn);

    void Select(int row, int column, bool focus = true)
    {
        if (row < 0 || column < 0 || row >= Sheet.Items.Count || column >= Sheet.Columns.Count) return;
        var cell = new DataGridCellInfo(Sheet.Items[row], Sheet.Columns[column]);
        Sheet.SelectedCells.Clear();
        Sheet.SelectedCells.Add(cell);
        Sheet.CurrentCell = cell;
        Sheet.ScrollIntoView(cell.Item, cell.Column);
        if (focus) Sheet.Focus();
    }
    void EditField(bool add, int col = -1)
    {
        if (csv == null || project == null || !IsTable || !Commit()) return;
        col = add ? csv.Width : col < 0 ? CurrentField : col;
        if (col <= 0) throw new InvalidDataException("请选择字段列");
        if (!SheetDialog.Field(new Project(project.Root), csv, col, this)) return;
        RefreshGrid();
        if (view == View.Fields) Select(col - 1, 1);
        else Select(0, col + (view == View.Raw ? 1 : 0));
    }
    void Operations(FrameworkElement anchor)
    {
        if (csv == null || !Commit()) return;
        var actions = new List<(string, string, Action)>();
        if (IsTable && CurrentField > 0)
        {
            actions.Add(("Edit", "编辑字段", () => EditField(false)));
            bool deleted = csv.FieldDeleted(CurrentField);
            actions.Add((deleted ? "Restore" : "Trash", deleted ? "恢复字段" : "删除字段", ToggleField));
        }
        if (view != View.Fields && Sheet.CurrentItem is Entry row && !csv[row.Row, 0].StartsWith("##"))
        {
            bool deleted = csv.Deleted(row.Row);
            actions.Add((deleted ? "Restore" : "Trash", deleted ? "恢复行" : "删除行", ToggleRow));
        }
        if (view == View.Raw) actions.Add(("Columns", "修正定义表头", () => { csv.ExpandHeader(); RefreshGrid(); }));
        actions.Add(("External", "打开源文件", OpenFile));
        Menu(anchor, actions.ToArray());
    }
    void ToggleField()
    {
        if (csv == null || project == null || active == null || !Commit()) return;
        int col = CurrentField;
        csv.ToggleField(col, project.IndexFields[active]);
        RefreshGrid();
        if (view == View.Fields) Select(col - 1, 1);
        Log(csv.FieldDeleted(col) ? "保存时将删除红色字段，可右键恢复" : "字段已恢复");
    }
    internal void AddRow()
    {
        if (csv == null || !Commit() || view == View.Fields) return;
        csv.ExpandHeader();
        csv.Add(new string[csv.Width]);
        RefreshGrid();
        Select(Sheet.Items.Count - 1, view == View.Raw && csv.Width > 1 ? 2 : 1);
    }
    void ToggleRow()
    {
        if (csv == null || !Commit() || view == View.Fields || Sheet.CurrentItem is not Entry row) return;
        if (csv[row.Row, 0].StartsWith("##")) throw new InvalidDataException("保留表头行");
        csv.Toggle(row.Row);
        RefreshGrid();
        Log(csv.Deleted(row.Row) ? "保存时将删除红色行，可右键恢复" : "已恢复行");
    }
    void Paste()
    {
        if (csv == null || view == View.Fields || !Clipboard.ContainsText() || !Commit()) return;
        if (Sheet.CurrentItem is not Entry row || ColumnIndex(Sheet.CurrentColumn) < 0)
            throw new InvalidDataException("请选择粘贴起始单元格");
        PasteBlock(row.Row, ColumnIndex(Sheet.CurrentColumn), Clipboard.GetText());
    }
    internal void PasteBlock(int r, int c, string text)
    {
        if (csv == null) return;
        var block = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToArray();
        if (block.Any(a => a.Length + c > csv.Width)) throw new InvalidDataException("粘贴内容超出列范围，请先添加字段");
        foreach (var line in block)
        {
            if (r >= csv.Count) csv.Add(new string[csv.Width]);
            for (int j = 0; j < line.Length; j++) csv[r, c + j] = line[j];
            r++;
        }
        RefreshGrid();
    }
    void ShowFind()
    {
        Finder.Visibility = Visibility.Visible;
        Query.Focus(); Query.SelectAll();
    }
    void Find()
    {
        if (!Commit() || Query.Text == "" || csv == null || Sheet.Items.Count == 0) return;
        int cols = Sheet.Columns.Count - 1;
        int index = Sheet.Items.IndexOf(Sheet.CurrentItem) * cols + (Sheet.CurrentColumn?.DisplayIndex ?? 0);
        int cells = Sheet.Items.Count * cols;
        for (int n = 0; n < cells; n++)
        {
            int pos = (Math.Max(0, index) + n) % cells;
            int r = pos / cols, c = pos % cols + 1;
            if (((Entry)Sheet.Items[r])[ColumnIndex(Sheet.Columns[c])].Contains(Query.Text, StringComparison.OrdinalIgnoreCase))
            { Select(r, c, false); Log("已定位到第 " + (r + 1) + " 行"); return; }
        }
        Log("没有匹配的单元格");
    }
}
