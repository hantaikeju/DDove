namespace DDove.LubanEditor;

// Headless integration test. The fixture and all writes live in a fresh temporary directory.
internal static class Checks
{
    public static void Run(string report)
    {
        var tmp = Directory.CreateTempSubdirectory("DDoveLuban-");
        try
        {
            var config = Path.Combine(tmp.FullName, "Config");
            var src = Path.Combine(Editor.Home, "Framework/Tests/Smoke/Luban/Config");
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(config, Path.GetRelativePath(src, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!); File.Copy(file, dst);
            }
            Directory.CreateDirectory(Path.Combine(tmp.FullName, "Client"));
            File.WriteAllText(Path.Combine(tmp.FullName, "Client/project.godot"), "config_version=5");
            Project Open() => new(config);
            using var editor = new Editor(null);
            editor.LoadProject(tmp.FullName, null, false);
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
            editor.LoadProject(tmp.FullName, drop, false);
            if (Environment.GetEnvironmentVariable("DDOVE_EDITOR_PREVIEW") is string preview)
            {
                editor.StartPosition = FormStartPosition.Manual;
                editor.Location = new(-8000, -8000); editor.ShowInTaskbar = false; editor.Show();
                Application.DoEvents();
                using var image = new Bitmap(editor.Width, editor.Height);
                editor.DrawToBitmap(image, new Rectangle(Point.Empty, editor.Size));
                image.Save(preview, System.Drawing.Imaging.ImageFormat.Png); editor.Hide();
            }
            var csv = editor.csv!;
            csv.Field(2, "marker", Types.Ref("int", "TbMarker", false, false, ""), "", "标记");
            csv.Field(3, "refs", Types.Ref("int", "TbMarker", true, true, "|"), "", "列表");
            csv.Field(4, "kind", "Kind", "", "分类");
            csv.Field(5, "quality", "demo.Quality", "", "品质");
            csv.Field(6, "award", "Reward", "", "奖励");
            csv.Field(7, "position", "demo.Point", "", "坐标");
            csv.Add("", "1", "7", "7|0", "Ore", "Rare", "7:2", "2:5");
            editor.Save();
            void Export(bool check, bool full, bool ok)
            {
                var r = Editor.Generate(tmp.FullName, "both", check, full).GetAwaiter().GetResult();
                Require((r.Exit == 0) == ok, File.ReadAllText(drop) + r.Log);
                if (!ok) Require(r.Log.Contains("9999"), r.Log);
            }
            var output = Path.Combine(tmp.FullName, "Client/Assets/Config/Tables.tres");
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
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
}
