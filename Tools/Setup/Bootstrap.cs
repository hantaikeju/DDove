using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("DDove · 环境准备")]
[assembly: AssemblyProduct("DDove")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace DDove.Setup
{
    // This bootstrap runs on Windows' .NET Framework, before Python or either SDK exists.
    internal static class Bootstrap
    {
        internal static readonly string Home = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName;
        internal static readonly string LogFile = Path.Combine(Home, @"Output\Setup.log");
        static readonly object Gate = new object();
        internal static Action<string,string,string> Update;

        static void Line(string text)
        {
            if (text == null) return;
            lock (Gate) File.AppendAllText(LogFile, text + Environment.NewLine, Encoding.UTF8);
            var parts = text.Split(new[] { '\t' }, 4);
            if (parts.Length == 4 && parts[0] == "@setup")
                Update?.Invoke(parts[1], parts[2], parts[3]);
        }

        static Dictionary<string,object> Read(string path)
            => new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));

        static string Find(string name)
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string path = dir.Trim().Trim('"');
                if (path.Length < 3 || !Path.IsPathRooted(path) ||
                    path.IndexOf(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var file = Path.Combine(path, name);
                if (File.Exists(file)) return file;
            }
            return null;
        }

        static ProcessStartInfo Start(string exe, string args)
        {
            var info = new ProcessStartInfo(exe, args) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Home,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["PYTHONUTF8"] = "1";
            info.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";
            return info;
        }

        static string Probe(string program, bool launcher = false)
        {
            if (program == null || !File.Exists(program)) return null;
            string args = (launcher ? "-3 " : "") + "-X utf8 -I -c \"import sys,struct; print(sys.executable); print(sys.version.split()[0]); sys.exit(sys.version_info < (3,10) or struct.calcsize('P')!=8)\"";
            var info = Start(program, args);
            try
            {
                using (var p = Process.Start(info))
                {
                    p.ErrorDataReceived += (_, e) => Line(e.Data);
                    p.BeginErrorReadLine();
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { p.Kill(); return null; }
                    var lines = output.Result.Trim().Split('\n');
                    if (p.ExitCode != 0 || lines.Length != 2) return null;
                    string path = lines[0].Trim();
                    if (!File.Exists(path)) return null;
                    Line("@setup\tpython\tok\t" + lines[1].Trim() + "  ·  x64");
                    return path;
                }
            }
            catch (System.ComponentModel.Win32Exception e) { Line(e.Message); return null; }
        }

        static string Python(bool install)
        {
            string paths = Path.Combine(Home, @"Environment\Local\paths.json");
            var pin = (Dictionary<string,object>)Read(Path.Combine(Home, @"Environment\toolchain.json"))["python"];
            string v = (string)pin["version"];
            string folder = Path.Combine(Home, ".local", "tools", "python-" + v);
            string portable = Path.Combine(folder, @"tools\python.exe");
            string chosen = null;
            if (File.Exists(paths) && Read(paths).TryGetValue("python", out object value) &&
                !String.IsNullOrWhiteSpace(value as string))
            {
                chosen = Path.GetFullPath(Path.Combine(Home, (string)value));
                if (!String.Equals(Path.GetFileName(chosen), "python.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("paths.json 中的 python 应指向 python.exe");
                var explicitPath = Probe(chosen);
                if (explicitPath != null) return explicitPath;
                if (!install) throw new InvalidDataException("本机 Python 配置不可用");
            }
            var found = Probe(portable) ?? Probe(Find("py.exe"), true) ?? Probe(Find("python.exe"));
            if (found != null) return found;
            if (!install) throw new InvalidOperationException("未找到 64 位 Python 3.10+，请运行安装模式。");
            if (Directory.Exists(folder)) throw new IOException("已有不完整的安装，请检查 " + folder);
            Line("@setup\tpython\tbusy\t下载并校验 Python " + v);
            string cache = Path.Combine(Home, @".local\downloads");
            Directory.CreateDirectory(cache);
            Directory.CreateDirectory(Path.GetDirectoryName(folder));
            string name = "python." + v + ".nupkg";
            string archive = Path.Combine(cache, name);
            string temp = folder + "-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(temp);
            try
            {
                string source = archive;
                if (!File.Exists(archive))
                {
                    source = Path.Combine(temp, name);
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    var urls = new[] { "https://api.nuget.org/v3-flatcontainer/python/" + v + "/" + name,
                                       "https://www.nuget.org/api/v2/package/python/" + v };
                    foreach (var url in urls)
                    {
                        try { using (var client = new WebClient()) client.DownloadFile(url, source); break; }
                        catch (WebException ex) { Line(ex.Message); if (url == urls[1]) throw; }
                    }
                }
                using (var file = File.OpenRead(source))
                using (var sha = SHA256.Create())
                {
                    if (!String.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""),
                                       (string)pin["sha256"], StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Python 安装包校验失败 " + source);
                }
                if (source != archive) File.Move(source, archive);
                ZipFile.ExtractToDirectory(archive, temp);
                if (!File.Exists(Path.Combine(temp, @"tools\python.exe"))) throw new InvalidDataException(name);
                Directory.Move(temp, folder);
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            return Probe(portable) ?? throw new InvalidOperationException("Python 启动失败，请查看日志。");
        }

        internal static int Run(bool install)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile));
                using (var guard = new FileStream(LogFile + ".lock", FileMode.OpenOrCreate,
                          FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                    File.WriteAllText(LogFile, DateTime.Now + (install ? "  install\n" : "  check\n"), Encoding.UTF8);
                    try
                    {
                        if (!File.Exists(Path.Combine(Home, @"Tools\setup_env.py")))
                            throw new FileNotFoundException("请在完整的 DDove 工作区中运行。");
                        Line("@setup\tpython\tbusy\t检查解释器…");
                        string python = Python(install);
                        var info = Start(python, "-u Tools/setup_env.py " + (install ? "--install" : "--check"));
                        using (var process = new Process { StartInfo = info })
                        {
                            process.OutputDataReceived += (_, e) => Line(e.Data);
                            process.ErrorDataReceived += (_, e) => Line(e.Data);
                            process.Start();
                            process.BeginOutputReadLine();
                            process.BeginErrorReadLine();
                            process.WaitForExit();
                            return process.ExitCode;
                        }
                    }
                    catch (Exception e)
                    {
                        Line(e.ToString());
                        Update?.Invoke("python", "error", e.Message);
                        return 1;
                    }
                }
            }
            catch (IOException) { Update?.Invoke("python", "error", "工作区忙或无法写入 Output，请稍后重试"); return 2; }
            catch (Exception e) { Update?.Invoke("python", "error", e.Message); return 2; }
        }
    }
}
