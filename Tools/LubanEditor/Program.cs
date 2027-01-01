using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using System.Text.Json;

namespace DDove.LubanEditor;

internal static class Palette
{
    public static readonly Color Teal = Color.FromArgb(10, 104, 94), Light = Color.FromArgb(242, 247, 248), Ink = Color.FromArgb(28, 49, 60);
}
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9F));
        try
        {
            if (args is ["--test", var path]) { Checks.Run(path); return 0; }
            Application.Run(new Editor(args.FirstOrDefault()));
            return 0;
        }
        catch (Exception e)
        {
            if (args.FirstOrDefault() == "--test") Console.Error.WriteLine(e);
            else MessageBox.Show(e.Message, "DDove · 启动失败");
            return 1;
        }
    }
}

internal class Editor : Form
{
    internal static readonly string Home = FindHome();
    static readonly string Last = Path.Combine(Home, ".local", "luban-editor-last.txt");
    static string FindHome()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Tools", "luban.py"))) return d.FullName;
        throw new DirectoryNotFoundException("请从 DDove 工作区启动");
    }
    internal Project? project;
    internal Csv? csv;
    internal readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        VirtualMode = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersWidth = 65,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.None,
        GridColor = Color.FromArgb(220, 228, 230),
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        ColumnHeadersHeight = 36,
        EnableHeadersVisualStyles = false,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText
    };
    readonly TreeView tree = new() { Dock = DockStyle.Fill, BackColor = Palette.Light, BorderStyle = BorderStyle.None, ItemHeight = 31, HideSelection = false };
    readonly TextBox source = new()
    {
        Multiline = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 10),
        BorderStyle = BorderStyle.None,
        MaxLength = 0,
        AcceptsTab = true,
        Visible = false
    };
    readonly TextBox log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        BackColor = Palette.Light,
        BorderStyle = BorderStyle.None,
        ForeColor = Palette.Ink,
        Dock = DockStyle.Bottom,
        Height = 98
    };
    readonly Label title = new() { AutoSize = true, ForeColor = Palette.Teal, Margin = new(12, 10, 2, 0) };
    readonly Label fileName = new() { Dock = DockStyle.Top, Height = 38, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new(12, 0, 0, 0) };
    readonly FlowLayoutPanel bar = Bar(), actions = Bar(), exports = Bar();
    readonly ComboBox target = new() { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new(6, 6, 4, 0) };
    readonly ComboBox mode = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new(6, 6, 4, 0) };
    readonly List<string> targets = [];
    string? active, before;
    bool bom, busy, changing;
    bool Dirty => csv?.Dirty == true || source.Modified;
    static FlowLayoutPanel Bar() => new() { Dock = DockStyle.Top, Padding = new(7, 4, 7, 4), AutoSize = true, BackColor = Palette.Light };
    void ActionButton(FlowLayoutPanel host, string caption, Action action, bool main = false)
    {
        var b = new Button
        {
            Text = caption,
            AutoSize = true,
            Height = 32,
            Padding = new(6, 2, 6, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = main ? Palette.Teal : Color.White,
            ForeColor = main ? Color.White : Palette.Ink
        };
        b.FlatAppearance.BorderSize = 0; b.Click += (_, _) => Safe(action); host.Controls.Add(b);
    }
    void Safe(Action action)
    {
        try { action(); } catch (Exception e) { Log(e.Message); MessageBox.Show(this, e.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
    void Log(string text) { log.Text = text; log.SelectionStart = log.TextLength; log.ScrollToCaret(); }
    void OpenFile(string? path)
    {
        if (path == null || !File.Exists(path)) return;
        if (!new[] { ".csv", ".xml", ".xlsx", ".json", ".conf", ".txt", ".xls" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
            throw new InvalidDataException("仅支持打开表格和定义文件");
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
    public Editor(string? path)
    {
        Text = "DDove  ·  Luban 配置编辑器"; Size = new(1180, 770); MinimumSize = new(850, 580); StartPosition = FormStartPosition.CenterScreen;
        ForeColor = Palette.Ink; BackColor = Color.White; KeyPreview = true;
        var side = new Panel { Dock = DockStyle.Left, Width = 222, Padding = new(8), BackColor = Palette.Light };
        side.Controls.Add(tree);
        var center = new Panel { Dock = DockStyle.Fill, Padding = new(5, 0, 5, 5) };
        center.Controls.AddRange([grid, source, fileName, actions]);
        exports.Dock = DockStyle.Bottom;
        Controls.AddRange([center, side, bar, log, exports]);
        ActionButton(bar, "打开工程", () =>
        {
            using var f = new FolderBrowserDialog { Description = "选择游戏根目录或 Config", InitialDirectory = Path.Combine(Home, "Projects") };
            if (f.ShowDialog(this) == DialogResult.OK && LeaveFile()) LoadProject(f.SelectedPath);
        }, true);
        ActionButton(bar, "刷新", () => { if (project != null && LeaveFile()) LoadProject(project.Root, active); });
        ActionButton(bar, "新建表", () => Create(0)); ActionButton(bar, "新建枚举", () => Create(1)); ActionButton(bar, "新建 Bean", () => Create(2));
        ActionButton(bar, "打开源文件", () => OpenFile(active));
        bar.Controls.Add(title);
        ActionButton(actions, "保存  Ctrl+S", Save, true);
        ActionButton(actions, "＋ 字段", () => EditField(true)); ActionButton(actions, "编辑字段", () => EditField(false));
        ActionButton(actions, "删除 / 恢复字段", ToggleField);
        ActionButton(actions, "＋ 数据行", AddRow); ActionButton(actions, "删除 / 恢复行", ToggleRow);
        ActionButton(actions, "修正定义表头", () => { csv?.ExpandHeader(); grid.Invalidate(); State(); });
        exports.Controls.AddRange([target, mode]); mode.Items.AddRange(["增量 · 只写差异", "全量 · 重写产物"]); mode.SelectedIndex = 0;
        ActionButton(exports, "仅校验", () => Export(true)); ActionButton(exports, "导出配置", () => Export(false), true);
        grid.RowTemplate.Height = 29; grid.ColumnHeadersDefaultCellStyle.BackColor = Palette.Light;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Palette.Teal;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(202, 235, 225); grid.DefaultCellStyle.SelectionForeColor = Palette.Ink;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 251, 252);
        grid.CellValueNeeded += (_, e) => { if (csv != null && e.RowIndex < csv.Count) e.Value = csv[e.RowIndex, e.ColumnIndex]; };
        grid.CellValuePushed += (_, e) => { if (csv == null) return; csv[e.RowIndex, e.ColumnIndex] = e.Value?.ToString() ?? ""; State(); };
        grid.CellFormatting += (_, e) =>
        {
            if (csv == null || e.RowIndex < 0 || e.RowIndex >= csv.Count) return;
            if (csv.Deleted(e.RowIndex) || csv.FieldDeleted(e.ColumnIndex)) e.CellStyle!.BackColor = Color.MistyRose;
            else if (csv[e.RowIndex, 0].StartsWith("##")) e.CellStyle!.ForeColor = Palette.Teal;
        };
        grid.RowPostPaint += (_, e) => TextRenderer.DrawText(e.Graphics, (e.RowIndex + 1).ToString(), Font,
            new Rectangle(e.RowBounds.Left, e.RowBounds.Top, grid.RowHeadersWidth - 8, e.RowBounds.Height), Palette.Ink,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        grid.ColumnHeaderMouseDoubleClick += (_, e) => { if (e.ColumnIndex > 0) Safe(() => EditField(false, e.ColumnIndex)); };
        tree.BeforeSelect += (_, e) => { if (!changing && e.Node?.Tag != null && !LeaveFile()) e.Cancel = true; };
        tree.AfterSelect += (_, e) => { if (!changing && e.Node?.Tag is string f) Safe(() => LoadFile(f)); };
        source.ModifiedChanged += (_, _) => State();
        FormClosing += (_, e) => { if (busy || !LeaveFile()) e.Cancel = true; };
        KeyDown += (_, e) =>
        {
            if (busy) return;
            if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; Safe(Save); }
            if (e.Control && e.KeyCode == Keys.V && grid.Focused && !grid.IsCurrentCellInEditMode) { e.SuppressKeyPress = true; Safe(Paste); }
        };
        Log("选择工程目录，或选择包含 luban.conf 的 Config 文件夹。");
        Shown += (_, _) => Safe(() =>
        {
            if (project == null && path == null && File.Exists(Last)) path = File.ReadAllText(Last);
            if (project == null && path != null && Directory.Exists(path)) LoadProject(path);
        });
    }
    void State() => fileName.Text = active == null ? "" : (Dirty ? "●  " : "") +
        Path.GetRelativePath(project!.Config, active) + (csv == null ? "" : $"      {csv.Count:N0} 行  ·  {csv.Width} 列");
    bool LeaveFile()
    {
        if (!grid.EndEdit()) return false;
        if (!Dirty) return true;
        var answer = MessageBox.Show(this, "保存当前文件的更改？", "未保存的编辑", MessageBoxButtons.YesNoCancel);
        if (answer == DialogResult.Cancel) return false;
        if (answer == DialogResult.Yes) { Safe(Save); return !Dirty; }
        return true;
    }
    internal void LoadProject(string root, string? preferred = null, bool remember = true)
    {
        var p = new Project(root);
        project = p; title.Text = Path.GetFileName(p.Root);
        changing = true;
        try
        {
            tree.Nodes.Clear(); var data = tree.Nodes.Add("数据表"); var defs = tree.Nodes.Add("类型和定义");
            foreach (var entry in p.Inputs) data.Nodes.Add(entry.Key).Tag = entry.Value;
            foreach (var f in p.Schemas) defs.Nodes.Add(Path.GetFileName(f)).Tag = f;
            defs.Nodes.Add("luban.conf").Tag = p.Conf; tree.ExpandAll();
            targets.Clear(); target.Items.Clear();
            foreach (var t in p.Targets) { targets.Add(t); target.Items.Add(t == "client" ? "客户端" : "服务端"); }
            if (targets.Count == 2) { targets.Add("both"); target.Items.Add("客户端 + 服务端"); }
            if (targets.Count > 0) target.SelectedIndex = 0;
            var all = data.Nodes.Cast<TreeNode>().Concat(defs.Nodes.Cast<TreeNode>()).ToArray();
            var node = all.FirstOrDefault(n => Equals(n.Tag, preferred)) ?? all[0];
            tree.SelectedNode = node; LoadFile((string)node.Tag!);
            if (remember) { Directory.CreateDirectory(Path.GetDirectoryName(Last)!); File.WriteAllText(Last, p.Root); }
            Log(p.Warnings.Count > 0 ? string.Join(Environment.NewLine, p.Warnings) : "已打开 " + p.Root + "    ·    双击列头编辑字段，Ctrl+V 粘贴表格。");
        }
        finally { changing = false; }
    }
    internal void LoadFile(string file)
    {
        csv = null; grid.Columns.Clear(); source.Clear(); source.Modified = false; active = file; before = null;
        var ext = Path.GetExtension(file).ToLowerInvariant();
        grid.Visible = ext == ".csv"; source.Visible = !grid.Visible;
        source.ReadOnly = ext is not (".xml" or ".json" or ".conf" or ".txt");
        State();
        if (ext == ".csv") { csv = new Csv(file); RefreshGrid(); }
        else if (source.ReadOnly) source.Text = "请使用「打开源文件」在外部应用中维护。";
        else { before = File.ReadAllText(file, FileChange.Strict); bom = FileChange.HasBom(file); source.Text = before; }
        source.Modified = false; State();
    }
    void RefreshGrid()
    {
        if (csv == null) return;
        grid.SuspendLayout();
        try
        {
            grid.Columns.Clear();
            int v = csv.Header("##var");
            for (int j = 0; j < csv.Width; j++)
            {
                string label = j == 0 ? "标记" : v < 0 ? "" : csv[v, j];
                if (label == "" && csv.Count > 1 && csv[1, 0] == "##var") label = csv[1, j];
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = label == "" ? $"列 {j + 1}" : label,
                    Width = j == 0 ? 100 : 158,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            }
            grid.RowCount = csv.Count;
            grid.Columns[0].Frozen = true; State();
        }
        finally { grid.ResumeLayout(); }
    }
    internal void Save()
    {
        if (!grid.EndEdit() || active == null || !Dirty) return;
        var file = active;
        if (csv != null) FileChange.Apply(csv.Change());
        else if (before != null)
        {
            if (file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) XDocument.Parse(source.Text);
            else if (file.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)) using (JsonDocument.Parse(source.Text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })) { }
            FileChange.Apply(new FileChange(file, before, source.Text, bom));
        }
        LoadFile(file); Log("已保存源文件。导出前请运行「仅校验」。");
    }
    void Create(int kind)
    {
        if (project == null || !LeaveFile()) return;
        var p = new Project(project.Root);
        string? created = null;
        if (kind == 0) created = SheetDialog.Table(p, this); else SheetDialog.Definition(p, kind == 2, this);
        LoadProject(p.Root, created ?? active);
    }
    void EditField(bool add, int col = -1)
    {
        if (csv == null || project == null || !grid.EndEdit()) return;
        if (!project.Inputs.Values.Contains(active)) throw new InvalidDataException("请选择数据表");
        col = add ? csv.Width : col < 0 ? grid.CurrentCell?.ColumnIndex ?? 0 : col;
        if (col == 0) throw new InvalidDataException("请选择字段列");
        if (SheetDialog.Field(new Project(project.Root), csv, col, this)) { RefreshGrid(); grid.CurrentCell = grid[col, 0]; }
    }
    void ToggleField()
    {
        if (csv == null || project == null || active == null || grid.CurrentCell == null || !grid.EndEdit()) return;
        if (!project.IndexFields.TryGetValue(active, out var index)) throw new InvalidDataException("请选择数据表");
        int col = grid.CurrentCell.ColumnIndex;
        csv.ToggleField(col, index);
        grid.InvalidateColumn(col);
        State();
        Log("红色标记的行或字段将在保存时删除。保存前再次点击可恢复。");
    }
    void AddRow()
    {
        if (csv == null || !grid.EndEdit()) return;
        csv.ExpandHeader();
        csv.Add(new string[csv.Width]); grid.RowCount = csv.Count; grid.CurrentCell = grid[Math.Min(1, csv.Width - 1), csv.Count - 1]; State();
    }
    void ToggleRow()
    {
        if (csv == null || grid.CurrentCell == null || !grid.EndEdit()) return;
        var row = grid.CurrentCell.RowIndex;
        if (csv[row, 0].StartsWith("##")) throw new InvalidDataException("保留表头行");
        csv.Toggle(row); grid.InvalidateRow(row); State();
    }
    void Paste()
    {
        if (csv == null || grid.CurrentCell == null || !Clipboard.ContainsText()) return;
        int r = grid.CurrentCell.RowIndex, c = grid.CurrentCell.ColumnIndex;
        var block = Clipboard.GetText().Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToArray();
        if (block.Any(a => a.Length + c > csv.Width)) throw new InvalidDataException("粘贴内容超出列范围，请先添加字段");
        foreach (var line in block) { if (r >= csv.Count) csv.Add(new string[csv.Width]); for (int j = 0; j < line.Length; j++) csv[r, c + j] = line[j]; r++; }
        grid.RowCount = csv.Count; grid.Invalidate(); State();
    }
    async void Export(bool validate)
    {
        if (project == null || target.SelectedIndex < 0 || busy) return;
        if (!grid.EndEdit() || Dirty) { Log("请先保存源文件，再校验或导出。"); return; }
        if (!validate && MessageBox.Show(this, "将更新所选目标的生成物，覆盖生成文件中的手工改动。继续？", "导出配置", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        busy = true; Enabled = false; Log("正在运行 Luban 严格校验…");
        try
        {
            var result = await Generate(project.Root, targets[target.SelectedIndex], validate, mode.SelectedIndex == 1);
            Log(result.Log + Environment.NewLine + (result.Exit != 0 ? "失败 · 请检查上方日志" : validate ? "校验通过 · 未写入" : "导出完成"));
        }
        catch (Exception e) { Log(e.Message); }
        finally { Enabled = true; busy = false; }
    }
    internal static async Task<(int Exit, string Log)> Generate(string game, string target, bool validate, bool full)
    {
        var start = new ProcessStartInfo("py")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Home
        };
        start.Environment["PYTHONUTF8"] = "1";
        foreach (string a in new[] { "-3", "Tools/luban.py", game, "--target", target }) start.ArgumentList.Add(a);
        if (validate) start.ArgumentList.Add("--validate"); else if (full) start.ArgumentList.Add("--full");
        using var process = Process.Start(start) ?? throw new IOException("无法启动 Python");
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        return (process.ExitCode, (await output) + (await errors));
    }
}
