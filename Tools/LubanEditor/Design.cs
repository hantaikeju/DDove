using System.Xml.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DDove.LubanEditor;

internal static class Types
{
    public static string Ref(string type, string table, bool optional, bool list, string separator)
    {
        if (string.IsNullOrWhiteSpace(table)) throw new InvalidDataException("请选择引用表");
        if (list && (separator.Length != 1 || ",#()".Contains(separator))) throw new InvalidDataException("分隔符无效");
        var names = table.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0) throw new InvalidDataException("引用目标不能为空");
        var tag = "ref=" + string.Join(',', names.Select(n => n + (optional ? "?" : "")));
        string s = type + "#" + (names.Length > 1 ? "(" + tag + ")" : tag);
        return list ? "(list#sep=" + separator + "),(" + s + ")" : s;
    }

    public static void Add(Project p, string qualified, bool bean, bool xml, string[][] rows, string sep, bool flags)
    {
        foreach (string part in qualified.Split('.')) Project.Identifier(part);
        if (rows.Length == 0 || p.Types.Contains(qualified)) throw new InvalidDataException("没有成员或类型重名");
        var seen = new HashSet<string>();
        var values = new HashSet<int>();
        foreach (var a in rows)
        {
            Project.Identifier(a[0]);
            if (!seen.Add(a[0]) || a[1].Length == 0) throw new InvalidDataException("成员重复或类型为空");
            if (!bean && (!int.TryParse(a[1], out int n) || !values.Add(n))) throw new InvalidDataException("枚举值需要唯一整数");
        }
        if (!xml)
        {
            var path = p.Schemas.Single(f => Path.GetFileName(f) == (bean ? "__beans__.csv" : "__enums__.csv"));
            var csv = new Csv(path);
            csv.ExpandHeader();
            if (csv[1, bean ? 11 : 9] != (bean ? "type" : "value") || csv[0, bean ? 9 : 7] != (bean ? "[*fields" : "[*items"))
                throw new InvalidDataException("定义表格式不同，请在源文件中维护");
            bool first = true;
            foreach (var a in rows)
            {
                string[] line = new string[csv.Width];
                if (first) { line[1] = qualified; if (bean) line[4] = sep; else line[2] = flags ? "true" : "false"; first = false; }
                line[bean ? 9 : 7] = a[0]; line[bean ? 11 : 9] = a[1]; line[bean ? 13 : 10] = a[2]; csv.Add(line);
            }
            FileChange.Apply(csv.Change());
            return;
        }
        var dot = qualified.LastIndexOf('.');
        var def = new XElement(bean ? "bean" : "enum", new XAttribute("name", qualified[(dot + 1)..]));
        if (bean && sep != "") def.SetAttributeValue("sep", sep);
        if (!bean && flags) def.SetAttributeValue("flags", "true");
        foreach (var a in rows)
            def.Add(new XElement("var", new XAttribute("name", a[0]), new XAttribute(bean ? "type" : "value", a[1]), new XAttribute("comment", a[2])));
        var module = new XElement("module", new XAttribute("name", dot < 0 ? "" : qualified[..dot]), def);
        var folder = p.XmlRoots.FirstOrDefault() ?? p.Resolve(p.Config, "Defines");
        var changes = new List<FileChange> { new(p.Resolve(folder, qualified + ".xml"), null, module + Environment.NewLine, false) };
        if (p.XmlRoots.Count == 0)
        {
            string before = File.ReadAllText(p.Conf, FileChange.Strict);
            // Strict JSON only. Never strip existing comments or activate unregistered files silently.
            var config = JsonNode.Parse(before)!;
            var schema = config["schemaFiles"]!.AsArray();
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new IOException("请先在 luban.conf 登记现有 Defines 目录");
            schema.Add(new JsonObject { ["fileName"] = "Defines", ["type"] = "" });
            changes.Add(new(p.Conf, before, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine, FileChange.HasBom(p.Conf)));
        }
        Directory.CreateDirectory(folder);
        FileChange.Apply(changes.ToArray());
    }
}

internal class SheetDialog : Form
{
    readonly TableLayoutPanel fields = new() { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new(12) };
    public readonly Button Confirm = new() { Text = "确定", Width = 98, Height = 34, DialogResult = DialogResult.OK, BackColor = Palette.Teal, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
    public SheetDialog(string title, int height = 440)
    {
        Text = title; StartPosition = FormStartPosition.CenterParent; BackColor = Color.White;
        ClientSize = new(560, height); MinimumSize = new(420, 280);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 54, Padding = new(6) };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Height = 34, Width = 80 };
        actions.Controls.AddRange([Confirm, cancel]); CancelButton = cancel;
        fields.ColumnStyles.Add(new(SizeType.Absolute, 110)); fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        Controls.Add(fields); Controls.Add(actions);
    }
    public T Item<T>(string label, T field, int height = 44) where T : Control
    {
        int row = fields.RowCount++; fields.RowStyles.Add(new(SizeType.Absolute, height));
        fields.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
        field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        fields.Controls.Add(field, 1, row); return field;
    }
    public TextBox Input(string label, string text = "") => Item(label, new TextBox { Text = text });
    public ComboBox Choose(string label, IEnumerable<string> names, string value = "", bool editable = false)
    {
        var c = Item(label, new ComboBox { DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList });
        c.Items.AddRange(names.Cast<object>().ToArray());
        if (c.Items.Count > 0) c.SelectedIndex = 0;
        if (value != "") c.Text = value;
        return c;
    }
    public CheckBox Check(string name, string label) => Item(name, new CheckBox { Text = label, AutoSize = true });
    public static string? Table(Project p, Form owner)
    {
        using var d = new SheetDialog("新建数据表 · Map", 286);
        var name = d.Input("表名", "TbItem"); var row = d.Input("行类型", "Item");
        var group = d.Choose("分组", new[] { "" }.Concat(p.Groups));
        d.Item("默认主键", new Label { Text = "id   ·   int       空分组跟随工程默认设置", AutoSize = true });
        if (d.ShowDialog(owner) != DialogResult.OK) return null;
        p.Create(name.Text.Trim(), row.Text.Trim(), group.Text);
        return p.Resolve(p.Data, row.Text.Trim() + ".csv");
    }
    public static bool Field(Project p, Csv csv, int col, Form owner)
    {
        using var d = new SheetDialog(col == csv.Width ? "新建字段" : "编辑字段", 545);
        string Get(string k) => csv.Header(k) is int i && i >= 0 ? csv[i, col] : "";
        var name = d.Input("字段名", Get("##var"));
        var comment = d.Input("说明", Get("##"));
        var group = d.Choose("分组", new[] { "" }.Concat(p.Groups), Get("##group"), true);
        var mode = d.Choose("生成方式", ["直接填写类型", "引用表", "列表", "引用列表", "集合 Set", "字典 Map"]);
        var types = new[] { "int", "string", "long", "float", "double", "bool", "byte", "short", "int?" }.Concat(p.Types.Order()).ToArray();
        var type = d.Choose("值类型", types, "int", true);
        var target = d.Choose("引用目标", p.Keys.Keys.Order(), "", true);
        var key = d.Choose("字典键", ["int", "string", "long"], "int", true);
        var sep = d.Input("列表分隔符", "|");
        var optional = d.Check("可选引用", "允许默认值，多表目标用英文逗号分隔");
        var expr = d.Input("Luban 类型", Get("##type") is { Length: > 0 } current ? current : "int");
        void Sync(object? sender, EventArgs args)
        {
            int m = mode.SelectedIndex;
            bool reference = m is 1 or 3;
            target.Enabled = optional.Enabled = reference;
            sep.Enabled = m is 2 or 3 or 4; key.Enabled = m == 5;
            expr.ReadOnly = m != 0;
            if (reference && p.Keys.TryGetValue(target.Text, out var id) && type.Text != id && sender != type) type.Text = id;
            if (m == 0 && sender != type) return;
            try
            {
                expr.Text = m switch
                {
                    1 or 3 => Types.Ref(type.Text, target.Text, optional.Checked, m == 3, sep.Text),
                    2 or 4 => $"({(m == 2 ? "list" : "set")}#sep={sep.Text}),{type.Text}",
                    5 => "map," + key.Text + "," + type.Text,
                    _ => type.Text
                };
            }
            catch (InvalidDataException) { expr.Text = ""; }
        }
        foreach (Control ctrl in new Control[] { mode, type, target, key, sep }) ctrl.TextChanged += Sync;
        optional.CheckedChanged += Sync; Sync(null, EventArgs.Empty);
        if (d.ShowDialog(owner) != DialogResult.OK) return false;
        csv.Field(col, name.Text.Trim(), expr.Text.Trim(), group.Text.Trim(), comment.Text); return true;
    }
    public static void Definition(Project p, bool bean, Form owner)
    {
        using var d = new SheetDialog(bean ? "新建 Bean" : "新建枚举", 520);
        var full = d.Input("类型全名", bean ? "common.Reward" : "item.Quality");
        var format = d.Choose("保存到", ["XML · Defines", "CSV · 定义表"]);
        var sep = bean ? d.Input("字段分隔符", ":") : null;
        var flags = bean ? null : d.Check("位枚举", "Flags");
        var grid = new DataGridView { Height = 210, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersWidth = 34, BackgroundColor = Palette.Light };
        grid.Columns.Add("name", "成员名"); grid.Columns.Add("value", bean ? "类型" : "固定值"); grid.Columns.Add("note", "说明");
        d.Item("成员", grid, 225);
        var hint = d.Item("提示", new Label { Text = "首次使用 XML 会将 Defines 加入 luban.conf。", AutoSize = true }, 56);
        format.SelectedIndexChanged += (_, _) => hint.Text = format.SelectedIndex == 0 ? "首次使用 XML 会将 Defines 加入 luban.conf。" : "按 Luban 多列表头写入，必要时会补齐范围标记。";
        if (d.ShowDialog(owner) != DialogResult.OK) return;
        grid.EndEdit();
        var rows = grid.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow)
            .Select(r => r.Cells.Cast<DataGridViewCell>().Select(c => c.Value?.ToString()?.Trim() ?? "").ToArray()).ToArray();
        Types.Add(p, full.Text.Trim(), bean, format.SelectedIndex == 0, rows, sep?.Text ?? "", flags?.Checked ?? false);
    }
}
