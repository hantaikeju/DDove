using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Text.Json;

namespace DDove.LubanEditor;

internal sealed class Project
{
    public readonly string Root, Config, Data, Tables;
    public readonly List<string> Schemas = [];
    public readonly List<string> XmlRoots = [];
    public readonly List<string> Targets = [];
    public readonly Dictionary<string, string> Inputs = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Types = [];
    public readonly HashSet<string> Groups = [];
    public readonly Dictionary<string, string> Keys = [];
    public readonly Dictionary<string, string> IndexFields = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> Warnings = [];
    public string Conf => Path.Combine(Config, "luban.conf");

    public Project(string path)
    {
        Config = File.Exists(Path.Combine(path, "luban.conf")) ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(path, "Config"));
        Root = Directory.GetParent(Config)!.FullName;
        using var doc = JsonDocument.Parse(File.ReadAllText(Conf), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var obj = doc.RootElement;
        Data = Resolve(Config, obj.GetProperty("dataDir").GetString()!);
        foreach (var group in obj.GetProperty("groups").EnumerateArray())
            foreach (var name in group.GetProperty("names").EnumerateArray()) Groups.Add(name.GetString()!);
        foreach (var t in obj.GetProperty("targets").EnumerateArray())
            if (t.GetProperty("name").GetString() is "client" or "server") Targets.Add(t.GetProperty("name").GetString()!);
        var registries = new List<string>();
        foreach (var item in obj.GetProperty("schemaFiles").EnumerateArray())
        {
            string file = Resolve(Config, item.GetProperty("fileName").GetString()!);
            string type = item.TryGetProperty("type", out var attr) ? attr.GetString() ?? "" : "";
            if (type == "" && Directory.Exists(file))
            {
                XmlRoots.Add(file);
                Schemas.AddRange(Directory.EnumerateFiles(file, "*.xml", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                }).Order());
            }
            else if (File.Exists(file)) Schemas.Add(file);
            else Warnings.Add("找不到定义文件 " + file);
            if (!file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) continue;
            if (type == "table") registries.Add(file);
            if (type is "enum" or "bean")
            {
                var csv = new Csv(file);
                for (int i = 1; i < csv.Count; i++)
                    if (csv[i, 0] == "" && csv[i, 1] != "") Types.Add(csv[i, 1]);
            }
        }
        Tables = registries.FirstOrDefault() ?? "";
        foreach (var file in registries)
        {
            var csv = new Csv(file);
            for (int i = 1; i < csv.Count; i++)
            {
                if (csv[i, 0] != "" || csv[i, 1] == "") continue;
                var name = csv[i, 1];
                var input = csv[i, csv.Column("input")];
                if (input.Length == 0 || input.IndexOfAny(['*', '?', ',', '|', '@', ';']) >= 0)
                { Warnings.Add(name + " · 复合数据源请打开源文件维护"); continue; }
                var pathName = Resolve(Data, input);
                Inputs.Add(name, pathName);
                IndexFields[pathName] = csv[i, csv.Column("index")];
                if (!File.Exists(pathName) || !pathName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) continue;
                var head = File.ReadLines(pathName).Take(12).ToArray();
                var fields = Csv.Parse(head.FirstOrDefault(l => l.StartsWith("##var,")) ?? "");
                var types = Csv.Parse(head.FirstOrDefault(l => l.StartsWith("##type,")) ?? "");
                var key = Array.IndexOf(fields, csv[i, csv.Column("index")]);
                if (key > 0 && key < types.Length && csv[i, csv.Column("mode")] == "map")
                    Keys[name] = types[key].Split('#')[0];
            }
        }
        foreach (var xml in Schemas.Where(p => p.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                foreach (var e in XDocument.Load(xml).Descendants().Where(e => e.Name.LocalName is "enum" or "bean"))
                    Types.Add(string.Join(".", e.AncestorsAndSelf().Reverse().Where(a => a == e || a.Name == "module")
                        .Select(a => (string?)a.Attribute("name")).Where(n => !string.IsNullOrEmpty(n))));
            }
            catch (System.Xml.XmlException e) { Warnings.Add(e.Message); }
        }
    }

    public string Resolve(string folder, string relative)
    {
        string full = Path.GetFullPath(relative, folder);
        if (!full.StartsWith(Config + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("路径超出 Config 目录 " + relative);
        for (var p = full; p != Config && p != null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("不允许链接路径 " + p);
        return full;
    }

    public void Create(string name, string row, string group)
    {
        Identifier(name); Identifier(row);
        if (Tables == "" || Inputs.ContainsKey(name) || Types.Contains(row)) throw new InvalidDataException("缺少表清单或名称重复");
        var csv = new Csv(Tables);
        var path = Resolve(Data, row + ".csv");
        var values = new string[csv.Width];
        foreach (var (k, v) in new Dictionary<string, string>
        {
            ["full_name"] = name,
            ["value_type"] = row,
            ["input"] = row + ".csv",
            ["index"] = "id",
            ["group"] = group,
            ["read_schema_from_file"] = "true",
            ["mode"] = "map"
        })
            values[csv.Column(k)] = v;
        csv.Add(values);
        FileChange.Apply(new(path, null, "##var,id\r\n##type,int\r\n##group,\r\n##,主键\r\n", true),
                         csv.Change());
    }

    public static void Identifier(string value)
    {
        if (!Regex.IsMatch(value, @"\A[A-Za-z_][A-Za-z0-9_]*\z")) throw new InvalidDataException("名称须为英文标识符 " + value);
    }
}

// Save only files whose on-disk content still matches the snapshot used for editing.
internal record FileChange(string Path, string? Before, string After, bool Bom)
{
    public static readonly UTF8Encoding Strict = new(false, true);
    public static bool HasBom(string path)
    {
        using var f = File.OpenRead(path);
        return f.ReadByte() == 239 && f.ReadByte() == 187 && f.ReadByte() == 191;
    }
    static void Write(string file, string text, bool bom, bool create)
    {
        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, text, new UTF8Encoding(bom, true));
            File.Move(tmp, file, !create);
        }
        finally { File.Delete(tmp); }
    }
    public static void Apply(params FileChange[] changes)
    {
        var done = new Stack<FileChange>();
        try
        {
            foreach (var c in changes)
            {
                if (c.Before != null && (File.ReadAllText(c.Path, Strict) != c.Before || HasBom(c.Path) != c.Bom))
                    throw new IOException("文件已被外部修改，请重新加载 " + c.Path);
                Write(c.Path, c.After, c.Bom, c.Before == null);
                done.Push(c);
            }
        }
        catch
        {
            foreach (var c in done)
                if (c.Before == null) File.Delete(c.Path); else Write(c.Path, c.Before, c.Bom, false);
            throw;
        }
    }
}

// Keep the source text and record offsets. Decode visible rows, retaining only edits and a small cache.
internal sealed class Csv
{
    readonly string path, original, newline;
    readonly bool bom;
    readonly List<(int Start, int Size)> rows = [];
    readonly Dictionary<int, string[]> edits = [], cache = [];
    readonly HashSet<int> removed = [], removedFields = [];
    public bool FieldDeleted(int col) => removedFields.Contains(col);
    public void ToggleField(int col, string index)
    {
        int v = Header("##var");
        if (v < 0 || col <= 0 || col >= Width) throw new InvalidDataException("请选中数据表字段");
        if (index.Split(',', StringSplitOptions.TrimEntries).Contains(this[v, col]))
            throw new InvalidDataException("请先在表定义中调整索引");
        if (!removedFields.Add(col)) removedFields.Remove(col);
    }
    public int Count => rows.Count;
    public int Width { get; private set; }
    public bool Dirty => edits.Count + removed.Count + removedFields.Count > 0;
    public bool Deleted(int row) => removed.Contains(row);
    public void Toggle(int row) { if (!removed.Add(row)) removed.Remove(row); }
    public Csv(string file)
    {
        path = file;
        bom = FileChange.HasBom(file);
        original = File.ReadAllText(file, FileChange.Strict);
        newline = original.Contains("\r\n") ? "\r\n" : "\n";
        bool quoted = false;
        int start = 0, width = 1;
        for (int i = 0; i < original.Length; i++)
        {
            char c = original[i];
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c == ',') width++;
            if (c != '\r' && c != '\n') continue;
            rows.Add((start, i - start)); Width = Math.Max(Width, width); width = 1;
            if (c == '\r' && i + 1 < original.Length && original[i + 1] == '\n') i++;
            start = i + 1;
        }
        if (quoted) throw new InvalidDataException("CSV 引号未闭合 " + file);
        if (start < original.Length) { rows.Add((start, original.Length - start)); Width = Math.Max(Width, width); }
        if (Width == 0 || Width > 4096) throw new InvalidDataException("表格为空或列数过多");
    }

    public static string[] Parse(string line)
    {
        if (!line.Contains('"')) return line.Split(',');
        var fields = new List<string>();
        var value = new StringBuilder(); bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == ',' && !quoted) { fields.Add(value.ToString()); value.Clear(); }
            else value.Append(c);
        }
        fields.Add(value.ToString()); return fields.ToArray();
    }
    static string Encode(string? v) => v == null ? "" : v.IndexOfAny([',', '"', '\n', '\r']) < 0 ? v : "\"" + v.Replace("\"", "\"\"") + "\"";
    string Raw(int i) => original.Substring(rows[i].Start, rows[i].Size);
    string[] Row(int i)
    {
        if (edits.TryGetValue(i, out var changed)) return changed;
        if (cache.TryGetValue(i, out var found)) return found;
        if (cache.Count >= 256) cache.Clear();
        return cache[i] = Parse(Raw(i));
    }
    public string this[int i, int j]
    {
        get => Row(i).ElementAtOrDefault(j) ?? "";
        set
        {
            if (j < Row(i).Length && this[i, j] == value) return;
            var a = edits.TryGetValue(i, out var changed) ? changed : (string[])Row(i).Clone();
            if (j >= a.Length) Array.Resize(ref a, j + 1);
            a[j] = value; edits[i] = a; Width = Math.Max(Width, j + 1);
        }
    }
    public int Column(string name) => Array.IndexOf(Row(0), name) is int j && j > 0 ? j :
        throw new InvalidDataException("缺少列 " + name);
    public int Header(string name) => Enumerable.Range(0, Math.Min(Count, 20)).FirstOrDefault(i => this[i, 0] == name, -1);
    public void Add(params string[] cells) { edits[rows.Count] = cells; rows.Add((0, 0)); Width = Math.Max(Width, cells.Length); }
    public void Field(int col, string name, string type, string group, string comment)
    {
        Project.Identifier(name);
        if (type.Length == 0) throw new InvalidDataException("请填写类型");
        int v = Header("##var"), t = Header("##type"), g = Header("##group"), c = Header("##");
        if (v < 0 || t < 0 || g < 0 || c < 0) throw new InvalidDataException("字段助手需要 ##var、##type、##group 和 ## 四行表头");
        if (Enumerable.Range(1, Width - 1).Any(j => j != col && this[v, j] == name))
            throw new InvalidDataException("字段重名 " + name);
        this[v, col] = name; this[t, col] = type; this[g, col] = group; this[c, col] = comment;
    }
    public void ExpandHeader()
    {
        foreach (var key in new[] { "*items", "*fields" })
        {
            int i = Array.IndexOf(Row(0), key);
            if (i > 0 && Count >= 2 && this[1, i] == "name" && this[0, Width - 1] == "" && this[1, Width - 1] != "")
            { this[0, i] = "[" + key; this[0, Width - 1] = key + "]"; }
        }
    }
    public FileChange Change()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < Count; i++)
        {
            if (removed.Contains(i)) continue;
            if (removedFields.Count > 0)
            {
                var fields = Row(i);
                sb.AppendJoin(',', Enumerable.Range(0, Width).Where(j => !removedFields.Contains(j))
                    .Select(j => Encode(fields.ElementAtOrDefault(j))));
                sb.Append(newline);
                continue;
            }
            if (edits.TryGetValue(i, out var row)) sb.AppendJoin(',', row.Select(Encode));
            else sb.Append(Raw(i));
            if (rows[i].Size > 0 || edits.ContainsKey(i)) sb.Append(',', Width - Row(i).Length);
            sb.Append(newline);
        }
        if (!original.EndsWith('\n') && !original.EndsWith('\r') && sb.Length > 0) sb.Length -= newline.Length;
        return new(path, original, sb.ToString(), bom);
    }
}
