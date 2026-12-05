// agentsii Codex Setup 2.2.0 -- engine (setup logic). Plain C# compiled with the .NET Framework compiler.
// Ported from the PowerShell version (2.0.1). One source, two builds: the default build targets Refuseless,
// building with /define:VENICE targets Venice (https://venice.ai). The API key is kept in memory and in ~/.codex/moha.key only; it is never logged.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Agentsii
{
    public static class AppInfo
    {
        public const string Version = "2.2.0";
    }

    // Everything that differs between the Refuseless build and the Venice build.
    public static class Brand
    {
#if VENICE
        public const string Name = "Venice";
        public const string Host = "api.venice.ai";
        public const string DefaultBaseUrl = "https://api.venice.ai/api/v1";
        public const string Slug = "codex-venice-setup";
        public const string AppTitle = "agentsii Codex Setup (Venice)";
        // Only uncensored / abliterated models (built-in list: VeniceModels.cs, from tools/gen_venice_models.py).
        public static readonly bool OnlyUncensored = true;
        public static readonly string[] Known = BakedModels.All.Select(b => b.Id).ToArray();
#else
        public const string Name = "Refuseless";
        public const string Host = "api.refuseless.com";
        public const string DefaultBaseUrl = "https://api.refuseless.com/v1";
        public const string Slug = "codex-refuseless-setup";
        public const string AppTitle = "agentsii Codex Setup";
        public static readonly bool OnlyUncensored = false;
        public static readonly string[] Known = { "glm-5.3-abliterated", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated", "deepseek-v4.1-flash-fast", "minimax-m3.1-flash" };
#endif
        public static string Recommended { get { return Known[0]; } }

        public static BakedModel Baked(string slug)
        {
            foreach (var b in BakedModels.All) if (b.Id == slug) return b;
            return null;
        }

        // Context size to assume for a known model when the API did not report one.
        public static double? KnownCtx(string slug)
        {
            var b = Baked(slug);
            if (b != null && b.Ctx > 0) return b.Ctx;
            if (BakedModels.All.Length == 0 && Known.Contains(slug)) return 1048576;
            return null;
        }
        public const string Description = "Connects the Codex app to " + Name + ". Paste your API key, choose a model, and it sets everything up.";
    }

    public class ApiResult
    {
        public int Status;
        public string Code = "";
        public string Message = "";
        public string Text = "";
        public object Json;
        public string ContentType = "";
    }

    public class ModelsResult
    {
        public bool Ok;
        public bool KeyError;
        public bool Fetched;
        public List<string> Models = new List<string>();
        public Dictionary<string, double> Ctx = new Dictionary<string, double>();
        // Reasoning efforts a model accepts, when the API reports them (Venice: model_spec.capabilities.reasoningEffortOptions).
        public Dictionary<string, List<string>> Efforts = new Dictionary<string, List<string>>();
        // Short label shown under each model in the list (e.g. "Uncensored", "Abliterated").
        public Dictionary<string, string> Notes = new Dictionary<string, string>();
        public string Message = "";
    }

    public class CheckResult
    {
        public bool Ok;
        public string Kind = "";
        public string Msg = "";
    }

    public class SetupResult
    {
        public bool Ok;
        public bool Tested;
        public string Message = "";
        public string Default = "";
        public List<string> Models = new List<string>();
    }

    public static class Json
    {
        static JavaScriptSerializer NewSer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        public static object Parse(string text)
        {
            try { return NewSer().DeserializeObject(text); } catch { return null; }
        }

        public static string Serialize(object o)
        {
            return NewSer().Serialize(o);
        }

        // Readable JSON (2-space indent), close to PowerShell's ConvertTo-Json output.
        public static string Pretty(object o)
        {
            var sb = new StringBuilder();
            WritePretty(sb, o, 0);
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int n) { sb.Append(' ', n * 2); }

        static void WritePretty(StringBuilder sb, object o, int depth)
        {
            var d = o as IDictionary<string, object>;
            if (d != null)
            {
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (var kv in d)
                {
                    Indent(sb, depth + 1);
                    sb.Append(Quote(kv.Key)).Append(": ");
                    WritePretty(sb, kv.Value, depth + 1);
                    if (++i < d.Count) sb.Append(',');
                    sb.Append('\n');
                }
                Indent(sb, depth); sb.Append('}');
                return;
            }
            var od = o as System.Collections.Specialized.OrderedDictionary;
            if (od != null)
            {
                var tmp = new Dictionary<string, object>();
                var order = new List<string>();
                foreach (DictionaryEntry e in od) { tmp[(string)e.Key] = e.Value; order.Add((string)e.Key); }
                if (order.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                for (int i = 0; i < order.Count; i++)
                {
                    Indent(sb, depth + 1);
                    sb.Append(Quote(order[i])).Append(": ");
                    WritePretty(sb, tmp[order[i]], depth + 1);
                    if (i < order.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                Indent(sb, depth); sb.Append('}');
                return;
            }
            var list = o as IEnumerable;
            if (list != null && !(o is string))
            {
                var items = new List<object>();
                foreach (var x in list) items.Add(x);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    Indent(sb, depth + 1);
                    WritePretty(sb, items[i], depth + 1);
                    if (i < items.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                Indent(sb, depth); sb.Append(']');
                return;
            }
            if (o == null) { sb.Append("null"); return; }
            if (o is bool) { sb.Append(((bool)o) ? "true" : "false"); return; }
            if (o is string) { sb.Append(Quote((string)o)); return; }
            if (o is double || o is float) { sb.Append(Convert.ToDouble(o).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (o is IFormattable) { sb.Append(((IFormattable)o).ToString(null, CultureInfo.InvariantCulture)); return; }
            sb.Append(Quote(o.ToString()));
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32) sb.Append("\\u" + ((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static object Get(object o, string key)
        {
            var d = o as IDictionary<string, object>;
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v;
            return null;
        }
    }

    public static class Engine
    {
        public static readonly bool IsWin = Environment.OSVersion.Platform == PlatformID.Win32NT;
        public static readonly string[] Known = Brand.Known;
        const int NodeMin = 18;
        public static int NpmTimeoutSec = 360;
        public static string BaseUrl = Brand.DefaultBaseUrl;
        public const string ProviderId = "moha";
        public static readonly string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) agentsii-codex-setup/" + AppInfo.Version;

        public static Action<string, string> LogCb;
        public static Action<string, string, string> ProgressCb;
        static readonly List<string> Secrets = new List<string>();
        static string LastProcText = "";

        public static void Init()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            var b = Environment.GetEnvironmentVariable("MOHA_BASE_URL");
            if (!string.IsNullOrEmpty(b)) BaseUrl = b.Trim().TrimEnd('/');
            var t = Environment.GetEnvironmentVariable("AGENTSII_NPM_TIMEOUT");
            int tv;
            if (!string.IsNullOrEmpty(t) && int.TryParse(t, out tv) && tv > 0) NpmTimeoutSec = tv;
        }

        public static void AddSecret(string s)
        {
            if (!string.IsNullOrEmpty(s) && s.Length >= 6 && !Secrets.Contains(s)) Secrets.Add(s);
        }

        public static string ProtectText(string t)
        {
            if (t == null) return "";
            foreach (var s in Secrets) if (!string.IsNullOrEmpty(s)) t = t.Replace(s, "***");
            t = Regex.Replace(t, @"(?i)\b(sk|rl)[-_][A-Za-z0-9_\-]{8,}", "***");
            t = Regex.Replace(t, @"(?i)(bearer\s+)[A-Za-z0-9._\-]{8,}", "$1***");
            return t;
        }

        public static void Log(string level, string msg)
        {
            msg = ProtectText(msg);
            if (LogCb != null) LogCb(level, msg); else Console.WriteLine("[" + level + "] " + msg);
        }

        public static void Progress(string id, string state, string detail)
        {
            if (ProgressCb != null) ProgressCb(id, state, ProtectText(detail));
        }

        public static string HomeDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
        }

        public static string CodexDir
        {
            get
            {
                var ch = Environment.GetEnvironmentVariable("CODEX_HOME");
                if (!string.IsNullOrEmpty(ch) && ch.Trim().Length > 0) return ch.Trim();
                return Path.Combine(HomeDir, ".codex");
            }
        }

        public static string TempDir
        {
            get { return Path.GetTempPath(); }
        }

        public static string TomlString(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in (s ?? ""))
            {
                int c = ch;
                if (ch == '\\') sb.Append("\\\\");
                else if (ch == '"') sb.Append("\\\"");
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\t') sb.Append("\\t");
                else if (c < 32 || c == 127) sb.Append("\\u" + c.ToString("x4"));
                else sb.Append(ch);
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string CleanKey(string k)
        {
            if (k == null) return "";
            k = Regex.Replace(k, "[\r\n\t]", "").Trim();
            k = Regex.Replace(k, "^(?i)bearer\\s+", "");
            k = Regex.Replace(k, "^[\"']|[\"']$", "");
            return k.Trim();
        }

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void WriteUtf8NoBom(string path, string text)
        {
            var tmp = path + ".tmp-" + Process.GetCurrentProcess().Id;
            File.WriteAllText(tmp, text, Utf8);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // ---------- PATH / Node / npm discovery ----------

        static string Env(string name) { return Environment.GetEnvironmentVariable(name) ?? ""; }

        static bool SameDir(string a, string b)
        {
            return string.Equals((a ?? "").Trim().TrimEnd('\\'), (b ?? "").Trim().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static void RefreshPath()
        {
            if (!IsWin) return;
            var m = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine);
            var u = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(m)) parts.Add(m);
            if (!string.IsNullOrEmpty(u)) parts.Add(u);
            var path = string.Join(";", parts);
            var extra = new[]
            {
                Path.Combine(Env("ProgramFiles"), "nodejs"),
                Path.Combine(Env("ProgramFiles(x86)"), "nodejs"),
                Path.Combine(Env("LOCALAPPDATA"), "Programs\\nodejs"),
                Path.Combine(Env("LOCALAPPDATA"), "moha-node"),
                Path.Combine(Env("APPDATA"), "npm"),
            };
            foreach (var d in extra)
            {
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                bool has = File.Exists(Path.Combine(d, "node.exe")) || File.Exists(Path.Combine(d, "npm.cmd")) || File.Exists(Path.Combine(d, "codex.cmd"));
                if (!has) continue;
                if (!path.Split(';').Any(p => SameDir(p, d))) path = d + ";" + path;
            }
            Environment.SetEnvironmentVariable("Path", path);
        }

        public static void AddUserPath(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            if (!IsWin)
            {
                Environment.SetEnvironmentVariable("PATH", dir + Path.PathSeparator + Env("PATH"));
                return;
            }
            var u = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
            var parts = u.Split(';').Where(p => p.Length > 0).ToList();
            if (!parts.Any(p => SameDir(p, dir)))
            {
                parts.Insert(0, dir);
                try { Environment.SetEnvironmentVariable("Path", string.Join(";", parts), EnvironmentVariableTarget.User); } catch { }
            }
            var cur = Env("Path");
            if (!cur.Split(';').Any(p => SameDir(p, dir))) Environment.SetEnvironmentVariable("Path", dir + ";" + cur);
        }

        static string FindOnPath(string name)
        {
            var sep = IsWin ? ';' : Path.PathSeparator;
            foreach (var d in Env("PATH").Split(sep))
            {
                if (string.IsNullOrEmpty(d)) continue;
                try
                {
                    var p = Path.Combine(d.Trim('"'), name);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        public static string FindNodeDir()
        {
            RefreshPath();
            if (IsWin)
            {
                var candidates = new List<string>();
                foreach (var d in Env("Path").Split(';')) if (d.Length > 0) candidates.Add(d);
                candidates.Add(Path.Combine(Env("ProgramFiles"), "nodejs"));
                candidates.Add(Path.Combine(Env("ProgramFiles(x86)"), "nodejs"));
                candidates.Add(Path.Combine(Env("LOCALAPPDATA"), "Programs\\nodejs"));
                candidates.Add(Path.Combine(Env("LOCALAPPDATA"), "moha-node"));
                foreach (var d in candidates)
                {
                    try { if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d.Trim('"'), "node.exe"))) return d.Trim('"').TrimEnd('\\'); }
                    catch { }
                }
                return null;
            }
            var n = FindOnPath("node");
            return n == null ? null : Path.GetDirectoryName(n);
        }

        public static string NodeExe()
        {
            var dir = FindNodeDir();
            if (dir != null)
            {
                var p = Path.Combine(dir, IsWin ? "node.exe" : "node");
                if (File.Exists(p)) return p;
            }
            return FindOnPath(IsWin ? "node.exe" : "node");
        }

        public static string NodeVer()
        {
            var node = NodeExe();
            if (node == null) return "";
            try
            {
                LastProcText = "";
                RunLogged(node, new[] { "-v" }, 60, null, false);
                return FirstLine(LastProcText);
            }
            catch { return ""; }
        }

        public static int NodeMajor()
        {
            var v = NodeVer();
            var m = Regex.Match(v ?? "", @"^v(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        static string FirstLine(string text)
        {
            foreach (var l in Regex.Split(text ?? "", "\r?\n")) if (l.Trim().Length > 0) return l.Trim();
            return "";
        }

        // ---------- HTTP ----------

        public static string HttpGetString(string url, int timeoutSec)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA;
            req.Timeout = timeoutSec * 1000;
            using (var resp = req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static void HttpDownload(string url, string file, int timeoutSec)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA;
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var f = File.Create(file))
                s.CopyTo(f);
        }

        public static bool InstallNodeZip()
        {
            var arch = Env("PROCESSOR_ARCHITECTURE") == "ARM64" ? "arm64" : "x64";
            const string baseUrl = "https://nodejs.org/dist/latest-v22.x";
            var sums = HttpGetString(baseUrl + "/SHASUMS256.txt", 60);
            string file = null;
            var rx = new Regex(@"^node-v[\d.]+-win-" + arch + @"\.zip$");
            foreach (var line in sums.Split('\n'))
            {
                var parts = Regex.Split(line.Trim(), @"\s+");
                if (parts.Length >= 2 && rx.IsMatch(parts[1])) { file = parts[1]; break; }
            }
            if (file == null) return false;
            var tmp = Path.Combine(TempDir, file);
            Log("info", "Downloading " + file + " ...");
            HttpDownload(baseUrl + "/" + file, tmp, 600);
            var dest = Path.Combine(Env("LOCALAPPDATA"), "moha-node");
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            var ex = Path.Combine(TempDir, "moha-node-" + Guid.NewGuid().ToString("N"));
            ZipFile.ExtractToDirectory(tmp, ex);
            var inner = Directory.GetFileSystemEntries(ex).FirstOrDefault();
            if (inner == null) return false;
            Directory.Move(inner, dest);
            try { File.Delete(tmp); } catch { }
            try { Directory.Delete(ex, true); } catch { }
            AddUserPath(dest);
            RefreshPath();
            return true;
        }

        static bool CommandExists(string name)
        {
            return FindOnPath(name) != null;
        }

        public static bool EnsureNode()
        {
            int m = NodeMajor();
            if (m >= NodeMin) { Log("ok", "Node.js is installed (" + NodeVer() + ")"); return true; }
            if (m > 0) Log("warn", "Node.js is too old. Installing a newer version..."); else Log("warn", "Node.js is not installed. Installing it now...");
            if (IsWin && CommandExists("winget.exe"))
            {
                Log("info", "Installing Node.js LTS with winget (if Windows asks a question, click Yes)...");
                RunLogged("winget", new[] { "install", "--id", "OpenJS.NodeJS.LTS", "-e", "--silent", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity" }, 600, null, true);
                Thread.Sleep(2000);
                RefreshPath();
            }
            if (NodeMajor() < NodeMin && IsWin)
            {
                Log("info", "Installing Node.js into your user folder (no admin needed)...");
                try { InstallNodeZip(); } catch (Exception e) { Log("warn", "Download failed: " + e.Message); }
                RefreshPath();
            }
            m = NodeMajor();
            if (m >= NodeMin) { Log("ok", "Installed Node.js (" + NodeVer() + ")"); return true; }
            if (!IsWin) { Log("error", "Could not install Node.js. Install the LTS version from https://nodejs.org and try again."); return false; }
            Log("error", "Could not install Node.js. Install the LTS version from https://nodejs.org and try again.");
            return false;
        }

        public static string NpmCmd()
        {
            var dir = FindNodeDir();
            if (dir != null)
            {
                if (IsWin)
                {
                    foreach (var n in new[] { "npm.cmd", "npm.exe" })
                    {
                        var p = Path.Combine(dir, n);
                        if (File.Exists(p)) return p;
                    }
                }
                else
                {
                    var p = Path.Combine(dir, "npm");
                    if (File.Exists(p)) return p;
                }
            }
            if (IsWin)
            {
                var c = FindOnPath("npm.cmd");
                if (c != null) return c;
            }
            return FindOnPath("npm");
        }

        public static string UserNpmPrefix()
        {
            if (IsWin) return Path.Combine(Env("APPDATA"), "npm");
            return Path.Combine(HomeDir, ".npm-global");
        }

        public static bool TestWritableDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var t = Path.Combine(dir, "agentsii-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(t, "ok");
                try { File.Delete(t); } catch { }
                return true;
            }
            catch { return false; }
        }

        public static string CodexCmd()
        {
            RefreshPath();
            var dirs = new List<string> { UserNpmPrefix() };
            var nd = FindNodeDir();
            if (nd != null) dirs.Add(nd);
            var pathVar = IsWin ? Env("Path") : Env("PATH");
            var sep = IsWin ? ';' : Path.PathSeparator;
            if (!string.IsNullOrEmpty(pathVar)) dirs.AddRange(pathVar.Split(sep));
            foreach (var d in dirs)
            {
                if (string.IsNullOrEmpty(d)) continue;
                try
                {
                    var dd = d.Trim('"');
                    if (IsWin)
                    {
                        foreach (var n in new[] { "codex.cmd", "codex.exe" })
                        {
                            var p = Path.Combine(dd, n);
                            if (File.Exists(p)) return p;
                        }
                    }
                    else
                    {
                        var p = Path.Combine(dd, "codex");
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
            }
            return null;
        }

        static void StopTree(Process p)
        {
            if (p == null) return;
            try
            {
                if (IsWin)
                {
                    var k = Process.Start(new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true });
                    if (k != null) k.WaitForExit(10000);
                }
                else p.Kill();
            }
            catch { }
        }

        // Windows command-line quoting (CommandLineToArgvW rules).
        public static string QuoteArg(string a)
        {
            if (a.Length > 0 && !Regex.IsMatch(a, "[\\s\"]")) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0;
                sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static string CmdLine(string exe, IEnumerable<string> arguments)
        {
            var q = new List<string>();
            var all = new List<string> { exe };
            if (arguments != null) all.AddRange(arguments);
            foreach (var a in all)
            {
                if (a == null) continue;
                if (IsWin) q.Add(a.IndexOfAny(new[] { ' ', '\t', '"' }) >= 0 ? "\"" + a.Replace("\"", "\"\"") + "\"" : a);
                else q.Add(QuoteArg(a));
            }
            return string.Join(" ", q);
        }

        // Run a process with stdin closed, output captured, and a timeout. Returns exit code (124 = timeout).
        public static int RunLogged(string exe, string[] argList, int timeoutSec, string workDir, bool showOutput)
        {
            if (string.IsNullOrEmpty(workDir)) workDir = TempDir;
            var psi = new ProcessStartInfo();
            if (IsWin)
            {
                var comspec = Env("ComSpec");
                psi.FileName = string.IsNullOrEmpty(comspec) ? "C:\\Windows\\System32\\cmd.exe" : comspec;
                psi.Arguments = "/d /s /c \"" + CmdLine(exe, argList) + "\"";
            }
            else
            {
                psi.FileName = exe;
                psi.Arguments = string.Join(" ", (argList ?? new string[0]).Select(QuoteArg));
            }
            psi.WorkingDirectory = workDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            var outSb = new StringBuilder();
            var errSb = new StringBuilder();
            var p = Process.Start(psi);
            p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outSb) outSb.Append(e.Data).Append('\n'); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.Append(e.Data).Append('\n'); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.StandardInput.Close();
            var sw = Stopwatch.StartNew();
            int lastBeat = 0;
            bool timedOut = false;
            while (!p.WaitForExit(500))
            {
                if (sw.Elapsed.TotalSeconds >= timeoutSec) { timedOut = true; StopTree(p); break; }
                int el = (int)sw.Elapsed.TotalSeconds;
                if (el >= lastBeat + 20)
                {
                    lastBeat = el;
                    Log("info", "Still working... " + el + "s elapsed (please wait)");
                }
            }
            if (!timedOut) p.WaitForExit();
            int code = 124;
            if (!timedOut) { try { code = p.ExitCode; } catch { code = 1; } }
            string text;
            lock (outSb) lock (errSb) text = outSb.ToString() + "\n" + errSb.ToString();
            LastProcText = text;
            if (showOutput && text.Length > 0)
            {
                var lines = Regex.Split(text, "\r?\n").Where(l => l.Trim().Length > 0)
                    .Select(l => Regex.Replace(l, "[\x00-\x08\x0b\x0c\x0e-\x1f]", "").TrimEnd()).ToList();
                if (lines.Count > 40) lines = lines.Take(20).Concat(new[] { "   ..." }).Concat(lines.Skip(lines.Count - 20)).ToList();
                foreach (var l in lines) Log("dim", "   " + l);
            }
            return code;
        }

        public static string TestCodexWorks()
        {
            var c = CodexCmd();
            if (c == null) return null;
            try
            {
                LastProcText = "";
                int r = RunLogged(c, new[] { "--version" }, 60, null, false);
                var v = FirstLine(LastProcText);
                if (r == 0 && v.Length > 0) return v;
            }
            catch { }
            return null;
        }

        public static int NpmCodexInstall(string npmCmd, string prefix)
        {
            Log("info", "This can take 1-3 minutes, please wait...");
            Environment.SetEnvironmentVariable("CI", "1");
            Environment.SetEnvironmentVariable("npm_config_yes", "true");
            Environment.SetEnvironmentVariable("npm_config_fund", "false");
            Environment.SetEnvironmentVariable("npm_config_audit", "false");
            Environment.SetEnvironmentVariable("npm_config_update_notifier", "false");
            Environment.SetEnvironmentVariable("npm_config_progress", "false");
            var a = new List<string>();
            if (!string.IsNullOrEmpty(prefix)) { a.Add("--prefix"); a.Add(prefix); }
            a.AddRange(new[] { "install", "-g", "@openai/codex@latest", "--no-fund", "--no-audit", "--prefer-online", "--foreground-scripts", "--loglevel", "http" });
            Log("dim", "   > " + CmdLine(npmCmd, a));
            return RunLogged(npmCmd, a.ToArray(), NpmTimeoutSec, null, true);
        }

        public static bool EnsureCodex()
        {
            var npm = NpmCmd();
            if (npm == null) { Log("error", "npm was not found. Restart the app and try again."); return false; }
            var existing = TestCodexWorks();
            if (existing != null) Log("info", "Codex is installed (" + existing + "). Updating to the latest version..."); else Log("info", "Installing Codex CLI...");

            string defaultPrefix = null;
            try
            {
                LastProcText = "";
                RunLogged(npm, new[] { "prefix", "-g" }, 60, null, false);
                defaultPrefix = Regex.Replace(LastProcText ?? "", @"\s", "");
                if (defaultPrefix.Length == 0) defaultPrefix = null;
            }
            catch { }
            var userPrefix = UserNpmPrefix();
            string usePrefix = null;
            if (defaultPrefix != null && TestWritableDir(defaultPrefix))
            {
                Log("info", "npm folder: " + defaultPrefix);
            }
            else
            {
                usePrefix = userPrefix;
                if (defaultPrefix != null) Log("warn", "The default npm folder is not writable (" + defaultPrefix + "). Installing into your user folder instead: " + userPrefix);
                else Log("info", "Installing into your user folder: " + userPrefix);
                if (!Directory.Exists(usePrefix)) Directory.CreateDirectory(usePrefix);
                AddUserPath(IsWin ? usePrefix : Path.Combine(usePrefix, "bin"));
            }

            bool okInstall = false;
            var prefixes = new List<string> { usePrefix };
            if (usePrefix != userPrefix) prefixes.Add(userPrefix);

            foreach (var pfx in prefixes)
            {
                if (pfx != null && pfx != usePrefix)
                {
                    Log("warn", "The first install did not work. Retrying in your user folder...");
                    if (!Directory.Exists(pfx)) Directory.CreateDirectory(pfx);
                    AddUserPath(IsWin ? pfx : Path.Combine(pfx, "bin"));
                }
                for (int tries = 1; tries <= 2; tries++)
                {
                    if (tries > 1) Log("warn", "The install took too long or failed. Retrying...");
                    int code = NpmCodexInstall(npm, pfx);
                    if (code == 0) { okInstall = true; break; }
                    if (code == 124) Log("error", "npm install timed out after 6 minutes (no response).");
                    else Log("warn", "npm install exited with code " + code + ".");
                }
                if (okInstall) break;
            }

            RefreshPath();
            var v = TestCodexWorks();
            if (v != null) { Log("ok", "Codex is ready (" + v + ")"); return true; }
            if (existing != null) { Log("warn", "The update failed, but the installed Codex still works (" + existing + ")."); return true; }
            Log("error", "Could not install Codex, or codex --version failed. Check your internet and try again.");
            return false;
        }

        // ---------- HTTP (provider API) ----------

        public static ApiResult InvokeApi(string method, string url, string key, string bodyJson, int timeoutSec)
        {
            var res = new ApiResult();
            HttpWebResponse resp = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.UserAgent = UA;
                req.Accept = "application/json";
                req.Timeout = timeoutSec * 1000;
                req.ReadWriteTimeout = timeoutSec * 1000;
                if (!string.IsNullOrEmpty(key)) req.Headers.Add("Authorization", "Bearer " + key);
                if (bodyJson != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(bodyJson);
                    req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }
                resp = (HttpWebResponse)req.GetResponse();
            }
            catch (WebException we)
            {
                resp = we.Response as HttpWebResponse;
                if (resp == null)
                {
                    res.Status = 0;
                    res.Code = we.Status.ToString();
                    res.Message = we.Message;
                    return res;
                }
            }
            catch (Exception e)
            {
                res.Status = 0;
                res.Code = "Error";
                res.Message = e.Message;
                return res;
            }
            res.Status = (int)resp.StatusCode;
            res.ContentType = resp.ContentType ?? "";
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) res.Text = sr.ReadToEnd();
            resp.Close();
            res.Json = Json.Parse(res.Text);
            return res;
        }

        public class Explanation { public string Kind; public string Msg; }

        public static Explanation Explain(ApiResult r)
        {
            if (r.Status == 0)
            {
                string code = r.Code + " " + r.Message;
                if (code.Contains("Timeout")) return new Explanation { Kind = "net", Msg = "The server did not respond in time. Check your internet and try again." };
                if (Regex.IsMatch(code, "NameResolutionFailure|ConnectFailure")) return new Explanation { Kind = "net", Msg = "Could not reach " + Brand.Host + ". Check your internet (or try a VPN)." };
                if (Regex.IsMatch(code, "TrustFailure|SecureChannelFailure|SSL|TLS")) return new Explanation { Kind = "net", Msg = "There is an SSL certificate problem. Security software or a proxy may be intercepting the connection." };
                return new Explanation { Kind = "net", Msg = "Could not connect to the server. Check your internet." };
            }
            string t = r.Text ?? "";
            if (t.Length > 4000) t = t.Substring(0, 4000);
            string apiMsg = "";
            var err = Json.Get(r.Json, "error");
            if (err is string) apiMsg = (string)err;
            else if (err != null)
            {
                var m0 = Json.Get(err, "message");
                if (m0 != null) apiMsg = m0.ToString();
            }
            bool isHtml = Regex.IsMatch(r.ContentType ?? "", "text/html") || Regex.IsMatch(t, @"^\s*<");
            if (isHtml && (r.Status == 403 || r.Status == 503 || Regex.IsMatch(t, "(?i)cloudflare|attention required|just a moment")))
                return new Explanation { Kind = "cf", Msg = "Cloudflare blocked the connection (this is not a problem with your key). Turn off your VPN or switch networks, then try again." };
            if (r.Status == 401 || Regex.IsMatch(apiMsg, @"(?i)invalid.*(api)?.?key|unauthori[sz]ed|incorrect api key"))
                return new Explanation { Kind = "key", Msg = "The API key is invalid or expired. Copy it again from the " + Brand.Name + " website." };
            if (r.Status == 402 || Regex.IsMatch(apiMsg, "(?i)insufficient|balance|credit|quota|payment"))
            {
                var m = "The key is valid but your balance is empty or too low. Add credit on " + Brand.Name + ".";
                if (apiMsg.Length > 0) m += " (" + apiMsg + ")";
                return new Explanation { Kind = "balance", Msg = m };
            }
            if (r.Status == 403)
            {
                var m = "This key does not have permission.";
                if (apiMsg.Length > 0) m += " (" + apiMsg + ")";
                return new Explanation { Kind = "key", Msg = m };
            }
            if (r.Status == 404)
            {
                var m = "The model or URL was not found.";
                if (apiMsg.Length > 0) m += " (" + apiMsg + ")";
                return new Explanation { Kind = "model", Msg = m };
            }
            if (r.Status == 429) return new Explanation { Kind = "rate", Msg = "Too many requests or you hit a limit. Wait a minute and try again." };
            if (r.Status >= 500) return new Explanation { Kind = "server", Msg = "The server has a problem right now (" + r.Status + "). Try again in a little while." };
            var mm = "Unexpected response (" + r.Status + ")";
            if (apiMsg.Length > 0) mm += ": " + apiMsg;
            return new Explanation { Kind = "other", Msg = mm };
        }

        static bool IsChatModel(object m)
        {
            var id = Json.Get(m, "id");
            if (id == null || id.ToString().Length == 0) return false;
            if (Regex.IsMatch(id.ToString(), "(?i)embed|whisper|tts|moderation|dall-?e|rerank")) return false;
            string type = "";
            var t1 = Json.Get(m, "type");
            var t2 = Json.Get(m, "object_type");
            if (t1 != null) type = t1.ToString(); else if (t2 != null) type = t2.ToString();
            if (type.Length > 0 && Regex.IsMatch(type, "(?i)embed|image|audio")) return false;
            // Codex needs tool calling and the Responses API. Skip models the API says are offline, cannot call tools,
            // or are E2EE (Venice refuses E2EE models on /responses).
            var spec = Json.Get(m, "model_spec");
            if (spec != null)
            {
                if (Json.Get(spec, "offline") is bool && (bool)Json.Get(spec, "offline")) return false;
                var caps = Json.Get(spec, "capabilities");
                var fc = Json.Get(caps, "supportsFunctionCalling");
                if (fc is bool && !(bool)fc) return false;
                var e2ee = Json.Get(caps, "supportsE2EE");
                if (e2ee is bool && (bool)e2ee) return false;
            }
            if (Brand.OnlyUncensored && UncensoredNote(m) == null) return false;
            return true;
        }

        // "Abliterated" / "Uncensored" when the model's id, name or description says so, else null.
        static string UncensoredNote(object m)
        {
            var spec = Json.Get(m, "model_spec");
            var blob = string.Join(" ", new[] { Json.Get(m, "id"), Json.Get(spec, "name"), Json.Get(spec, "description") }.Where(x => x != null).Select(x => x.ToString()));
            if (Regex.IsMatch(blob, "(?i)abliterat")) return "Abliterated";
            if (Regex.IsMatch(blob, "(?i)uncensor|heretic|unrestricted")) return "Uncensored";
            return null;
        }

        public static Dictionary<string, string> BakedNotes()
        {
            var r = new Dictionary<string, string>();
            foreach (var b in BakedModels.All) if (!string.IsNullOrEmpty(b.Note)) r[b.Id] = b.Note;
            return r;
        }

        // Codex reasoning levels, in order. "none"/"minimal" are left out: Codex is set up with reasoning on.
        static readonly string[] EffortOrder = { "low", "medium", "high", "xhigh", "max" };
        static readonly string[] DefaultEfforts = { "low", "high", "max" };

        static List<string> EffortOptions(object m)
        {
            var r = new List<string>();
            var opts = Json.Get(Json.Get(Json.Get(m, "model_spec"), "capabilities"), "reasoningEffortOptions") as IEnumerable;
            if (opts == null || opts is string) return r;
            foreach (var o in opts)
            {
                var e = o == null ? "" : o.ToString().Trim().ToLowerInvariant();
                if (EffortOrder.Contains(e) && !r.Contains(e)) r.Add(e);
            }
            return EffortOrder.Where(r.Contains).ToList();
        }

        public static List<string> EffortsFor(string slug, Dictionary<string, List<string>> effortsBySlug)
        {
            List<string> l;
            if (effortsBySlug != null && effortsBySlug.TryGetValue(slug, out l) && l != null && l.Count > 0) return l;
            return DefaultEfforts.ToList();
        }

        public static string DefaultEffort(string slug, Dictionary<string, List<string>> effortsBySlug)
        {
            var l = EffortsFor(slug, effortsBySlug);
            return l.Contains("low") ? "low" : l[0];
        }

        static double? Num(object o)
        {
            if (o == null) return null;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return null; }
        }

        public static ModelsResult GetModels(string key)
        {
            key = CleanKey(key);
            AddSecret(key);
            var res = new ModelsResult();
            if (string.IsNullOrEmpty(key) || key.Length < 8 || Regex.IsMatch(key, @"\s"))
            {
                res.KeyError = true; res.Message = "The API key is empty or looks invalid."; return res;
            }
            var r = InvokeApi("GET", BaseUrl + "/models", key, null, 45);
            var models = new List<string>();
            var data = Json.Get(r.Json, "data") as IEnumerable;
            if (r.Status == 200 && data != null)
            {
                foreach (var m in data)
                {
                    if (!IsChatModel(m)) continue;
                    var id = Json.Get(m, "id").ToString().Trim();
                    if (id.Length == 0 || models.Contains(id)) continue;
                    models.Add(id);
                    double? ctx = Num(Json.Get(m, "context_length")) ?? Num(Json.Get(m, "context_window")) ?? Num(Json.Get(m, "max_context_length"));
                    if (ctx == null)
                    {
                        var tp = Json.Get(m, "top_provider");
                        if (tp != null) ctx = Num(Json.Get(tp, "context_length"));
                    }
                    if (ctx != null) res.Ctx[id] = ctx.Value;
                    var eff = EffortOptions(m);
                    if (eff.Count > 0) res.Efforts[id] = eff;
                    var note = UncensoredNote(m);
                    if (note != null && Brand.OnlyUncensored) res.Notes[id] = note;
                }
            }
            if (models.Count > 0)
            {
                res.Ok = true; res.Fetched = true;
                res.Message = "Fetched " + models.Count + " model(s) from your account.";
            }
            else
            {
                Explanation e = r.Status == 200 ? new Explanation { Kind = "other", Msg = Brand.OnlyUncensored ? "no uncensored models were in the list" : "The model list came back empty." } : Explain(r);
                if (e.Kind == "key") { res.KeyError = true; res.Message = e.Msg; return res; }
                res.Ok = true;
                res.Message = "Could not fetch the model list (" + e.Msg + "). Using the known list instead.";
                models = Known.ToList();
                foreach (var b in BakedModels.All)
                {
                    if (b.Ctx > 0) res.Ctx[b.Id] = b.Ctx;
                    if (b.Efforts != null && b.Efforts.Length > 0) res.Efforts[b.Id] = b.Efforts.ToList();
                }
                foreach (var kv in BakedNotes()) res.Notes[kv.Key] = kv.Value;
            }
            var pref = Known.Where(k => models.Contains(k)).ToList();
            var rest = models.Where(m => !Known.Contains(m)).OrderBy(m => m, StringComparer.Ordinal).ToList();
            res.Models = pref.Concat(rest).ToList();
            return res;
        }

        public static CheckResult TestResponses(string key, string model, string effort)
        {
            var body = new System.Collections.Specialized.OrderedDictionary();
            body["model"] = model;
            body["input"] = "Reply with just: OK";
            var re = new System.Collections.Specialized.OrderedDictionary();
            re["effort"] = string.IsNullOrEmpty(effort) ? "low" : effort;
            body["reasoning"] = re;
            body["stream"] = false;
            body["store"] = false;
            body["max_output_tokens"] = 512;
            var r = InvokeApi("POST", BaseUrl + "/responses", key, Json.Serialize(body), 120);
            if (r.Status >= 200 && r.Status < 300) return new CheckResult { Ok = true };
            var e = Explain(r);
            return new CheckResult { Ok = false, Kind = e.Kind, Msg = e.Msg };
        }

        // ---------- config writing ----------

        public static string ProfileName(string slug)
        {
            var p = Regex.Replace(slug, "[^A-Za-z0-9_-]+", "_").Trim('_');
            if (p.Length == 0) p = "model";
            return p;
        }

        static readonly Dictionary<string, string> EffortText = new Dictionary<string, string>
        {
            { "low", "Light reasoning (faster)" }, { "medium", "Balanced reasoning" }, { "high", "Deeper reasoning" },
            { "xhigh", "Extra deep reasoning" }, { "max", "Maximum reasoning" }
        };

        static System.Collections.Specialized.OrderedDictionary ModelEntry(string slug, int priority, double? ctx, Dictionary<string, List<string>> effortsBySlug)
        {
            long cw = 131072;
            if (ctx != null && ctx.Value > 0) cw = (long)Math.Floor(ctx.Value);
            else if (Brand.KnownCtx(slug) != null) cw = (long)Math.Floor(Brand.KnownCtx(slug).Value);
            var d = new System.Collections.Specialized.OrderedDictionary();
            d["slug"] = slug;
            d["display_name"] = slug;
            d["description"] = Brand.Name + " (moha)";
            d["priority"] = priority;
            d["visibility"] = "list";
            d["context_window"] = cw;
            d["max_context_window"] = cw;
            d["input_modalities"] = new[] { "text" };
            d["default_reasoning_level"] = DefaultEffort(slug, effortsBySlug);
            var levels = new List<object>();
            foreach (var e in EffortsFor(slug, effortsBySlug))
            {
                var l = new System.Collections.Specialized.OrderedDictionary();
                l["effort"] = e; l["description"] = EffortText[e];
                levels.Add(l);
            }
            d["supported_reasoning_levels"] = levels;
            d["default_reasoning_summary"] = "none";
            d["base_instructions"] = "";
            d["shell_type"] = "shell_command";
            d["apply_patch_tool_type"] = "freeform";
            d["effective_context_window_percent"] = 95;
            d["experimental_supported_tools"] = new object[0];
            d["support_verbosity"] = false;
            d["supported_in_api"] = true;
            d["supports_parallel_tool_calls"] = false;
            d["supports_reasoning_summaries"] = true;
            var tp = new System.Collections.Specialized.OrderedDictionary();
            tp["limit"] = 10000; tp["mode"] = "bytes";
            d["truncation_policy"] = tp;
            return d;
        }

        public class WriteResult { public string Config; public string Key; public string Catalog; }

        // Write key file, catalog, config.toml and per-model profiles. Existing files with these names are replaced
        // (this is how setup works without a separate cleanup step).
        public static WriteResult WriteCodexConfig(string key, List<string> models, string chosen, Dictionary<string, double> ctxBySlug, Dictionary<string, List<string>> effortsBySlug)
        {
            var home = CodexDir;
            if (!Directory.Exists(home)) Directory.CreateDirectory(home);

            var keyFile = Path.Combine(home, "moha.key");
            WriteUtf8NoBom(keyFile, key);
            if (!IsWin) { try { var c = Process.Start(new ProcessStartInfo("chmod", "600 \"" + keyFile + "\"") { UseShellExecute = false }); c.WaitForExit(5000); } catch { } }

            var entries = new List<object>();
            int i = 0;
            foreach (var s in models)
            {
                i++;
                double? ctx = null;
                double cv;
                if (ctxBySlug != null && ctxBySlug.TryGetValue(s, out cv)) ctx = cv;
                entries.Add(ModelEntry(s, i, ctx, effortsBySlug));
            }
            var catalog = new System.Collections.Specialized.OrderedDictionary();
            catalog["models"] = entries;
            var catalogFile = Path.Combine(home, "moha_models.json");
            WriteUtf8NoBom(catalogFile, Json.Pretty(catalog) + "\n");

            string authCmd;
            string[] authArgs;
            if (IsWin)
            {
                authCmd = Env("ComSpec");
                if (string.IsNullOrEmpty(authCmd)) authCmd = "C:\\Windows\\System32\\cmd.exe";
                authArgs = new[] { "/d", "/c", "type", "moha.key" };
            }
            else { authCmd = "/bin/cat"; authArgs = new[] { "moha.key" }; }
            var argsToml = string.Join(", ", authArgs.Select(TomlString));
            var lines = new[]
            {
                "# Written by agentsii Codex Setup " + AppInfo.Version + " -- Codex on " + Brand.Name + " (provider moha)",
                "# The API key is not in this file. It is stored in moha.key and read by the auth command below.",
                "# Switch models:  /model inside the Codex app,  or  codex -m <model-name>,  or  codex -p <profile>.",
                "",
                "model_provider = " + TomlString(ProviderId),
                "model = " + TomlString(chosen),
                "model_reasoning_effort = " + TomlString(DefaultEffort(chosen, effortsBySlug)),
                "model_catalog_json = " + TomlString(catalogFile),
                "",
                "[model_providers." + ProviderId + "]",
                "name = \"moha\"",
                "base_url = " + TomlString(BaseUrl),
                "wire_api = \"responses\"",
                "requires_openai_auth = false",
                "",
                "[model_providers." + ProviderId + ".auth]",
                "command = " + TomlString(authCmd),
                "args = [" + argsToml + "]",
                "cwd = " + TomlString(home),
                ""
            };
            var cfgFile = Path.Combine(home, "config.toml");
            WriteUtf8NoBom(cfgFile, string.Join("\n", lines));

            // replace old per-model profile files that this tool wrote earlier
            foreach (var f in Directory.GetFiles(home, "*.config.toml"))
            {
                try
                {
                    string first = null;
                    using (var sr = new StreamReader(f)) first = sr.ReadLine();
                    if (first != null && first.StartsWith("# moha-profile")) File.Delete(f);
                }
                catch { }
            }
            var profiles = new List<object>();
            var seen = new HashSet<string>();
            foreach (var s in models)
            {
                var p = ProfileName(s);
                if (!seen.Add(p)) continue;
                WriteUtf8NoBom(Path.Combine(home, p + ".config.toml"), "# moha-profile (" + Brand.Slug + ")\nmodel_provider = \"moha\"\nmodel = " + TomlString(s) + "\nmodel_reasoning_effort = " + TomlString(DefaultEffort(s, effortsBySlug)) + "\n");
                var pr = new System.Collections.Specialized.OrderedDictionary();
                pr["p"] = p; pr["s"] = s;
                profiles.Add(pr);
            }
            var result = new System.Collections.Specialized.OrderedDictionary();
            result["version"] = AppInfo.Version;
            result["default_model"] = chosen;
            result["models"] = profiles;
            WriteUtf8NoBom(Path.Combine(home, "moha-setup-result.json"), Json.Pretty(result));
            return new WriteResult { Config = cfgFile, Key = keyFile, Catalog = catalogFile };
        }

        // ---------- real Codex test ----------

        public static CheckResult CodexSelfTest()
        {
            var codex = CodexCmd();
            if (codex == null) return new CheckResult { Ok = false, Msg = "Codex was not found." };
            var td = Path.Combine(TempDir, "agentsii-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(td);
            int code = RunLogged(codex, new[] { "exec", "--skip-git-repo-check", "--ephemeral", "-s", "read-only", "Reply with exactly: OK" }, 150, td, true);
            try { Directory.Delete(td, true); } catch { }
            if (code == 0) return new CheckResult { Ok = true, Msg = "Codex is working on " + Brand.Name + "." };
            if (code == 124) return new CheckResult { Ok = false, Msg = "Codex took too long and did not reply." };
            return new CheckResult { Ok = false, Msg = "Codex could not reply (exit code " + code + "). See the log above." };
        }

        // ---------- full setup ----------

        public static SetupResult Setup(string key, string chosen, List<string> models, Dictionary<string, double> ctxBySlug, Dictionary<string, List<string>> effortsBySlug)
        {
            key = CleanKey(key);
            AddSecret(key);
            var result = new SetupResult();

            Progress("node", "running", "");
            if (!EnsureNode()) { Progress("node", "error", ""); result.Message = "Node.js could not be installed."; return result; }
            Progress("node", "done", NodeVer());

            Progress("codex", "running", "");
            if (!EnsureCodex()) { Progress("codex", "error", ""); result.Message = "Codex could not be installed."; return result; }
            Progress("codex", "done", TestCodexWorks() ?? "");

            Progress("config", "running", "");
            if (models == null || models.Count == 0)
            {
                var m = GetModels(key);
                models = m.Models; ctxBySlug = m.Ctx; effortsBySlug = m.Efforts;
            }
            if (models.Count == 0) models = Known.ToList();
            if (string.IsNullOrEmpty(chosen) || !models.Contains(chosen)) chosen = models[0];
            var ordered = new List<string> { chosen };
            ordered.AddRange(models.Where(m => m != chosen));
            var w = WriteCodexConfig(key, ordered, chosen, ctxBySlug, effortsBySlug);
            Log("ok", "Wrote settings to: " + w.Config);
            Log("ok", "Saved the API key securely to: " + w.Key);
            Log("ok", "Added " + ordered.Count + " model(s) to Codex. Default: " + chosen);
            Progress("config", "done", chosen);

            Progress("test", "running", "");
            Log("info", "Testing " + chosen + " (Responses API)...");
            var t = TestResponses(key, chosen, DefaultEffort(chosen, effortsBySlug));
            if (t.Ok) Log("ok", Brand.Name + " replied on " + chosen); else Log("warn", "Test call failed: " + t.Msg);
            Log("info", "Testing Codex itself...");
            var c = CodexSelfTest();
            if (c.Ok) Log("ok", c.Msg); else Log("warn", c.Msg);

            result.Ok = true;
            result.Default = chosen;
            result.Models = ordered;
            if (t.Ok && c.Ok) { result.Tested = true; Progress("test", "done", ""); }
            else
            {
                Progress("test", "warn", "");
                result.Message = !t.Ok ? t.Msg : c.Msg;
            }
            return result;
        }
    }
}
