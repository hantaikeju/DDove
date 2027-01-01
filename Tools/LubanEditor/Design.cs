using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DDove.LubanEditor;

internal static class Types
{
    // Reopen only expressions the form can reproduce exactly. Other Luban syntax stays editable as text.
    internal record FieldSpec(int Mode, string Value, string Target = "", bool Optional = false,
        string Separator = "|", string Key = "int");

    internal static FieldSpec Describe(string expression)
    {
        const string atom = @"[\w.]+\??";
        var map = Regex.Match(expression, $@"\Amap,({atom}),({atom})\z");
        if (map.Success) return new(5, map.Groups[2].Value, Key: map.Groups[1].Value);
        var container = Regex.Match(expression, @"\A\((list|set)#sep=([^,#()])\),(.+)\z");
        var sep = container.Success ? container.Groups[2].Value : "|";
        string value = container.Success ? container.Groups[3].Value : expression;
        if (Regex.IsMatch(value, $@"\A{atom}\z"))
            return new(!container.Success ? 0 : container.Groups[1].Value == "list" ? 2 : 4, value, Separator: sep);
        var link = Regex.Match(value, $@"\A\(?({atom})#\(?ref=([\w.?,]+)\)?\)?\z");
        if (link.Success && container.Groups[1].Value != "set")
        {
            string type = link.Groups[1].Value, names = link.Groups[2].Value;
            bool optional = names.EndsWith('?');
            string targets = names.Replace("?", "");
            if (targets.Split(',').All(n => n.Length > 0) &&
                Ref(type, targets, optional, container.Success, sep) == expression)
                return new(container.Success ? 3 : 1, type, targets, optional, sep);
        }
        return new(0, expression);
    }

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
