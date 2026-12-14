// agentsii Codex / Claude Setup 2.3.0 -- engine (setup logic). Plain C# compiled with the .NET Framework compiler.
// Ported from the PowerShell version (2.0.1). The API key is never logged.
// Default build: Codex on Refuseless (key in ~/.codex/moha.key).
// /define:CLAUDE build: Claude Code (and a Claude Desktop import file) on Refuseless (key in ~/.claude/settings.json).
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
        public const string Version = "2.3.0";
    }

    // What this build sets up. The Codex build is unchanged; the Claude build (/define:CLAUDE) targets Claude Code.
    public static class Brand
    {
#if CLAUDE
        public static readonly bool Claude = true;
        public const string AppName = "agentsii Claude Setup";
        public const string Tool = "Claude Code";
        public const string CliId = "claude";
        public const string UaName = "agentsii-claude-setup";
#else
        public static readonly bool Claude = false;
        public const string AppName = "agentsii Codex Setup";
        public const string Tool = "Codex";
        public const string CliId = "codex";
        public const string UaName = "agentsii-codex-setup";
#endif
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
        public string Fast = "";
        public string DesktopFile = "";
        public string Bridge = "";
        public bool CopyReady;          // Claude (agentsii), the separate Claude app, is set up and can be opened
        public string CopyVersion = "";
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
        public static readonly string[] Known = { "glm-5.3-abliterated", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated", "deepseek-v4.1-flash-fast", "minimax-m3.1-flash" };
        // Claude Code's npm package needs Node.js 22 or newer; Codex works from 18.
        static readonly int NodeMin = Brand.Claude ? 22 : 18;
        public static int NpmTimeoutSec = 360;
        public static string BaseUrl = "https://api.refuseless.com/v1";
        public const string ProviderId = "moha";
        public static readonly string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Brand.UaName + "/" + AppInfo.Version;
        // Fast models for Claude Code's background tasks (the "haiku" slot), first one the account has wins.
        public static readonly string[] FastPref = { "deepseek-v4.1-flash-abliterated-fast", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated", "deepseek-v4.1-flash-fast" };
        // Oldest Claude Code that reads the modelPicker setting.
        static readonly int[] ClaudeMinVersion = { 2, 1, 242 };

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
            return Unbrand(t);
        }

        // What the app shows carries its own name only: the API provider's name and web addresses are replaced with
        // "agentsii" in every line it displays or logs, in error messages from the server, and in the bridge's errors.
        public static string Unbrand(string t)
        {
            if (string.IsNullOrEmpty(t) || t.IndexOf("refuseless", StringComparison.OrdinalIgnoreCase) < 0) return t ?? "";
            // A full stop or other mark right after an address ends the sentence, not the address: it stays.
            t = Regex.Replace(t, @"(?i)\bhttps?://[^\s""'<>(){}\[\]\\,]*refuseless[^\s""'<>(){}\[\]\\,]*(?<![.;:!?])", "agentsii");
            t = Regex.Replace(t, @"(?i)\b(?:[a-z0-9-]+\.)*refuseless\.[a-z]{2,}\b", "agentsii");
            return Regex.Replace(t, "(?i)refuseless", "agentsii");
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
                bool has = File.Exists(Path.Combine(d, "node.exe")) || File.Exists(Path.Combine(d, "npm.cmd")) || File.Exists(Path.Combine(d, "codex.cmd")) || File.Exists(Path.Combine(d, "claude.cmd"));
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

        // Find an npm-installed CLI: the user npm folder first, then the Node.js folder, extra folders, then PATH.
        static string FindCli(string baseName, IEnumerable<string> extraDirs)
        {
            RefreshPath();
            var dirs = new List<string> { UserNpmPrefix() };
            var nd = FindNodeDir();
            if (nd != null) dirs.Add(nd);
            if (extraDirs != null) dirs.AddRange(extraDirs);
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
                        foreach (var n in new[] { baseName + ".cmd", baseName + ".exe" })
                        {
                            var p = Path.Combine(dd, n);
                            if (File.Exists(p)) return p;
                        }
                    }
                    else
                    {
                        var p = Path.Combine(dd, baseName);
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
            }
            return null;
        }

        public static string CodexCmd() { return FindCli("codex", null); }

        // Claude Code: npm install (claude.cmd), or Anthropic's native installer (~/.local/bin/claude.exe).
        public static string ClaudeCmd() { return FindCli("claude", new[] { Path.Combine(ClaudeHome, ".local", "bin") }); }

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
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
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

        static string TestCliWorks(string cmd)
        {
            if (cmd == null) return null;
            try
            {
                LastProcText = "";
                int r = RunLogged(cmd, new[] { "--version" }, 60, null, false);
                var v = FirstLine(LastProcText);
                if (r == 0 && v.Length > 0) return v;
            }
            catch { }
            return null;
        }

        public static string TestCodexWorks() { return TestCliWorks(CodexCmd()); }
        public static string TestClaudeWorks() { return TestCliWorks(ClaudeCmd()); }
        public static string TestToolWorks() { return Brand.Claude ? TestClaudeWorks() : TestCodexWorks(); }

        // "2.1.337 (Claude Code)" >= {2,1,242}?
        public static bool VersionAtLeast(string text, int[] min)
        {
            var m = Regex.Match(text ?? "", @"(\d+)\.(\d+)\.(\d+)");
            if (!m.Success) return false;
            for (int i = 0; i < 3; i++)
            {
                int v = int.Parse(m.Groups[i + 1].Value);
                if (v != min[i]) return v > min[i];
            }
            return true;
        }

        public static int NpmInstall(string npmCmd, string prefix, string package)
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
            a.AddRange(new[] { "install", "-g", package, "--no-fund", "--no-audit", "--prefer-online", "--foreground-scripts", "--loglevel", "http" });
            Log("dim", "   > " + CmdLine(npmCmd, a));
            return RunLogged(npmCmd, a.ToArray(), NpmTimeoutSec, null, true);
        }

        // Install (or update) the CLI this build sets up: Codex is always updated to the latest version;
        // Claude Code is left alone when it is new enough (it updates itself), and installed or updated otherwise.
        public static bool EnsureCli()
        {
            string label = Brand.Claude ? "Claude Code" : "Codex CLI";
            string package = Brand.Claude ? "@anthropic-ai/claude-code@latest" : "@openai/codex@latest";
            var npm = NpmCmd();
            if (npm == null) { Log("error", "npm was not found. Restart the app and try again."); return false; }
            var existing = TestToolWorks();
            if (Brand.Claude && existing != null)
            {
                if (VersionAtLeast(existing, ClaudeMinVersion)) { Log("ok", "Claude Code is installed (" + existing + ")"); return true; }
                Log("info", "Claude Code is installed (" + existing + ") but too old. Updating to the latest version...");
            }
            else if (existing != null) Log("info", Brand.Tool + " is installed (" + existing + "). Updating to the latest version...");
            else Log("info", "Installing " + label + "...");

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
                    int code = NpmInstall(npm, pfx, package);
                    if (code == 0) { okInstall = true; break; }
                    if (code == 124) Log("error", "npm install timed out after 6 minutes (no response).");
                    else Log("warn", "npm install exited with code " + code + ".");
                }
                if (okInstall) break;
            }

            RefreshPath();
            var v = TestToolWorks();
            if (v != null) { Log("ok", Brand.Tool + " is ready (" + v + ")"); return true; }
            if (Brand.Claude && IsWin && CommandExists("winget.exe"))
            {
                Log("info", "Trying winget instead (Anthropic.ClaudeCode). If Windows asks a question, click Yes...");
                RunLogged("winget", new[] { "install", "--id", "Anthropic.ClaudeCode", "-e", "--silent", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity" }, 600, null, true);
                Thread.Sleep(2000);
                RefreshPath();
                v = TestToolWorks();
                if (v != null) { Log("ok", "Claude Code is ready (" + v + ")"); return true; }
            }
            if (existing != null) { Log("warn", "The update failed, but the installed " + Brand.Tool + " still works (" + existing + ")."); return true; }
            Log("error", "Could not install " + Brand.Tool + ", or its --version check failed. Check your internet and try again.");
            return false;
        }

        // ---------- HTTP (Refuseless) ----------

        public static ApiResult InvokeApi(string method, string url, string key, string bodyJson, int timeoutSec, Dictionary<string, string> headers = null, bool direct = false)
        {
            var res = new ApiResult();
            HttpWebResponse resp = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                if (direct) req.Proxy = null; // the local bridge: never through a system proxy
                req.Method = method;
                req.UserAgent = UA;
                req.Accept = "application/json";
                req.Timeout = timeoutSec * 1000;
                req.ReadWriteTimeout = timeoutSec * 1000;
                if (!string.IsNullOrEmpty(key)) req.Headers.Add("Authorization", "Bearer " + key);
                if (headers != null) foreach (var h in headers) req.Headers.Add(h.Key, h.Value);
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
                if (Regex.IsMatch(code, "NameResolutionFailure|ConnectFailure")) return new Explanation { Kind = "net", Msg = "Could not reach the agentsii server. Check your internet (or try a VPN)." };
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
            apiMsg = Unbrand(apiMsg);
            bool isHtml = Regex.IsMatch(r.ContentType ?? "", "text/html") || Regex.IsMatch(t, @"^\s*<");
            if (isHtml && (r.Status == 403 || r.Status == 503 || Regex.IsMatch(t, "(?i)cloudflare|attention required|just a moment")))
                return new Explanation { Kind = "cf", Msg = "Cloudflare blocked the connection (this is not a problem with your key). Turn off your VPN or switch networks, then try again." };
            if (r.Status == 401 || Regex.IsMatch(apiMsg, @"(?i)invalid.*(api)?.?key|unauthori[sz]ed|incorrect api key"))
                return new Explanation { Kind = "key", Msg = "The API key is invalid or expired. Check the key and paste it again." };
            if (r.Status == 402 || Regex.IsMatch(apiMsg, "(?i)insufficient|balance|credit|quota|payment"))
            {
                var m = "The key is valid but your balance is empty or too low. Add credit and try again.";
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
            return true;
        }

        static double? Num(object o)
        {
            if (o == null) return null;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return null; }
        }

        public static ModelsResult GetRefuselessModels(string key)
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
                }
            }
            if (models.Count > 0)
            {
                res.Ok = true; res.Fetched = true;
                res.Message = "Fetched " + models.Count + " model(s) from your account.";
            }
            else
            {
                Explanation e = r.Status == 200 ? new Explanation { Kind = "other", Msg = "The model list came back empty." } : Explain(r);
                if (e.Kind == "key") { res.KeyError = true; res.Message = e.Msg; return res; }
                res.Ok = true;
                res.Message = "Could not fetch the model list (" + e.Msg + "). Using the known list instead.";
                models = Known.ToList();
            }
            var pref = Known.Where(k => models.Contains(k)).ToList();
            var rest = models.Where(m => !Known.Contains(m)).OrderBy(m => m, StringComparer.Ordinal).ToList();
            res.Models = pref.Concat(rest).ToList();
            return res;
        }

        public static CheckResult TestResponses(string key, string model)
        {
            var body = new System.Collections.Specialized.OrderedDictionary();
            body["model"] = model;
            body["input"] = "Reply with just: OK";
            var re = new System.Collections.Specialized.OrderedDictionary();
            re["effort"] = "low";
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

        static System.Collections.Specialized.OrderedDictionary ModelEntry(string slug, int priority, double? ctx)
        {
            long cw = 131072;
            if (ctx != null && ctx.Value > 0) cw = (long)Math.Floor(ctx.Value);
            else if (Known.Contains(slug)) cw = 1048576;
            var d = new System.Collections.Specialized.OrderedDictionary();
            d["slug"] = slug;
            d["display_name"] = slug;
            d["description"] = "agentsii";
            d["priority"] = priority;
            d["visibility"] = "list";
            d["context_window"] = cw;
            d["max_context_window"] = cw;
            d["input_modalities"] = new[] { "text" };
            d["default_reasoning_level"] = "low";
            var levels = new List<object>();
            foreach (var pair in new[] { new[] { "low", "Light reasoning (faster)" }, new[] { "high", "Deeper reasoning" }, new[] { "max", "Maximum reasoning" } })
            {
                var l = new System.Collections.Specialized.OrderedDictionary();
                l["effort"] = pair[0]; l["description"] = pair[1];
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
        public static WriteResult WriteCodexConfig(string key, List<string> models, string chosen, Dictionary<string, double> ctxBySlug)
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
                entries.Add(ModelEntry(s, i, ctx));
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
                "# Written by agentsii Codex Setup " + AppInfo.Version + " -- Codex on agentsii (provider moha)",
                "# The API key is not in this file. It is stored in moha.key and read by the auth command below.",
                "# Switch models:  /model inside the Codex app,  or  codex -m <model-name>,  or  codex -p <profile>.",
                "",
                "model_provider = " + TomlString(ProviderId),
                "model = " + TomlString(chosen),
                "model_reasoning_effort = \"low\"",
                "model_catalog_json = " + TomlString(catalogFile),
                "",
                "[model_providers." + ProviderId + "]",
                "name = \"agentsii\"",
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
            BackUpCodexConfig(cfgFile);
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
                WriteUtf8NoBom(Path.Combine(home, p + ".config.toml"), "# moha-profile (agentsii)\nmodel_provider = \"moha\"\nmodel = " + TomlString(s) + "\nmodel_reasoning_effort = \"low\"\n");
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

        // ---------- "Restore the original Codex" ----------
        // Setup keeps the user's own config.toml as config.before-agentsii.toml before it writes its own, and
        // RestoreCodex puts that copy back. Older versions of this setup kept no copy: then only the agentsii parts
        // are taken out of config.toml. Codex itself, Node.js, the user's Codex sign-in (auth.json) and chats stay.

        public const string CodexBackupName = "config.before-agentsii.toml";
        static readonly string[] CodexOwnFiles = { "moha.key", "moha_models.json", "moha-setup-result.json" };

        // A config.toml written by this setup (any version), or one that uses its provider.
        public static bool IsOurCodexConfig(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.StartsWith("# Written by agentsii") || l.StartsWith("# Written by codex-refuseless-setup")) return true;
                if (Regex.IsMatch(l, @"^\[\s*model_providers\s*\.\s*(moha|""moha""|'moha')\s*[\].]")) return true;
                if (Regex.IsMatch(l, @"^model_provider\s*=\s*(""moha""|'moha')")) return true;
            }
            return false;
        }

        // Before setup writes config.toml: the user's own file is kept, the newest one wins. A file this setup wrote
        // is never kept, so the copy always holds the settings from before agentsii.
        static void BackUpCodexConfig(string cfgFile)
        {
            try
            {
                if (!File.Exists(cfgFile) || IsOurCodexConfig(File.ReadAllText(cfgFile))) return;
                File.Copy(cfgFile, Path.Combine(Path.GetDirectoryName(cfgFile), CodexBackupName), true);
                Log("info", "Kept your own Codex settings as " + CodexBackupName + ". \"Restore the original Codex\" puts them back.");
            }
            catch (Exception e) { Log("warn", "Could not keep a copy of your Codex settings: " + e.Message); }
        }

        static List<string> OurProfileFiles(string home)
        {
            var res = new List<string>();
            if (!Directory.Exists(home)) return res;
            foreach (var f in Directory.GetFiles(home, "*.config.toml"))
            {
                try
                {
                    string first;
                    using (var sr = new StreamReader(f)) first = sr.ReadLine();
                    if (first != null && first.StartsWith("# moha-profile")) res.Add(f);
                }
                catch { }
            }
            return res;
        }

        // Environment variables that older or hand-made setups used for this provider (Windows, this user and all users).
        static bool PointsToProvider(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            if (v.IndexOf("refuseless", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            try { var h = new Uri(BaseUrl).Host; return h.Length > 0 && v.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; }
        }

        static readonly EnvironmentVariableTarget[] EnvScopes = { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine };

        static string EnvAt(string name, EnvironmentVariableTarget scope)
        {
            try { return Environment.GetEnvironmentVariable(name, scope) ?? ""; } catch { return ""; }
        }

        // Is any part of agentsii in Codex? (The setup window then offers "Restore the original Codex".)
        public static bool CodexHasAgentsii()
        {
            var home = CodexDir;
            try
            {
                foreach (var n in CodexOwnFiles) if (File.Exists(Path.Combine(home, n))) return true;
                var cfg = Path.Combine(home, "config.toml");
                if (File.Exists(cfg) && IsOurCodexConfig(File.ReadAllText(cfg))) return true;
                if (OurProfileFiles(home).Count > 0) return true;
            }
            catch { }
            if (IsWin)
                foreach (var sc in EnvScopes)
                    if (EnvAt("MOHA_API_KEY", sc).Length > 0 || PointsToProvider(EnvAt("OPENAI_BASE_URL", sc)) || PointsToProvider(EnvAt("OPENAI_API_BASE", sc))) return true;
            return false;
        }

        public class RestoreResult
        {
            public bool Ok = true;
            public string Config = "none";  // restored | cleaned | removed | kept | none
            public List<string> Done = new List<string>();
            public List<string> Problems = new List<string>();
        }

        public static RestoreResult RestoreCodex()
        {
            var r = new RestoreResult();
            var home = CodexDir;
            var keys = new List<string>();  // the saved key, to recognise it in OPENAI_API_KEY
            Log("info", "Restoring the original Codex in " + home);

            // 1. config.toml: the user's own copy from before setup, or the file without the agentsii parts
            var cfg = Path.Combine(home, "config.toml");
            var backup = Path.Combine(home, CodexBackupName);
            try
            {
                string text = File.Exists(cfg) ? File.ReadAllText(cfg) : null;
                bool ours = text != null && IsOurCodexConfig(text);
                if (File.Exists(backup) && (text == null || ours))
                {
                    File.Copy(backup, cfg, true);
                    File.Delete(backup);
                    r.Config = "restored";
                    Done(r, "Put back your own Codex settings (config.toml from before setup).");
                }
                else if (ours)
                {
                    var rest = WithoutAgentsii(text);
                    if (HasTomlContent(rest))
                    {
                        WriteUtf8NoBom(cfg, rest);
                        r.Config = "cleaned";
                        Done(r, "Took agentsii out of config.toml. Your other Codex settings stay.");
                    }
                    else
                    {
                        File.Delete(cfg);
                        r.Config = "removed";
                        Done(r, "Removed the agentsii settings file (config.toml). Codex uses its normal settings.");
                    }
                }
                else if (text != null)
                {
                    r.Config = "kept";
                    Log("info", "config.toml does not use agentsii: left as it is.");
                }
            }
            catch (Exception e) { Problem(r, "Could not restore config.toml: " + e.Message + " Close the Codex app and try again."); }

            // 2. the key, the model list, the setup note and the per-model profiles
            try
            {
                var kf = Path.Combine(home, "moha.key");
                if (File.Exists(kf)) { var k = File.ReadAllText(kf).Trim(); if (k.Length > 0) { AddSecret(k); keys.Add(k); } }
            }
            catch { }
            var gone = new List<string>();
            foreach (var n in CodexOwnFiles) gone.Add(Path.Combine(home, n));
            gone.AddRange(OurProfileFiles(home));
            int removedFiles = 0;
            foreach (var f in gone)
            {
                if (!File.Exists(f)) continue;
                try { File.Delete(f); removedFiles++; }
                catch (Exception e) { Problem(r, "Could not delete " + Path.GetFileName(f) + ": " + e.Message); }
            }
            if (removedFiles > 0) Done(r, "Deleted " + removedFiles + " agentsii file(s) from the Codex folder: the saved API key, the model list and the per-model settings.");

            // 3. environment variables that point Codex at this provider (older or hand-made setups)
            if (IsWin)
            {
                foreach (var sc in EnvScopes)
                {
                    var moha = EnvAt("MOHA_API_KEY", sc).Trim();
                    if (moha.Length > 0) { AddSecret(moha); keys.Add(moha); }
                }
                foreach (var sc in EnvScopes)
                {
                    var b1 = EnvAt("OPENAI_BASE_URL", sc);
                    var b2 = EnvAt("OPENAI_API_BASE", sc);
                    var ok = EnvAt("OPENAI_API_KEY", sc).Trim();
                    bool toProvider = PointsToProvider(b1) || PointsToProvider(b2);
                    if (EnvAt("MOHA_API_KEY", sc).Length > 0) RemoveEnv(r, "MOHA_API_KEY", sc);
                    if (PointsToProvider(b1)) RemoveEnv(r, "OPENAI_BASE_URL", sc);
                    if (PointsToProvider(b2)) RemoveEnv(r, "OPENAI_API_BASE", sc);
                    if (ok.Length > 0 && (toProvider || keys.Contains(ok))) RemoveEnv(r, "OPENAI_API_KEY", sc);
                }
            }

            if (r.Done.Count == 0 && r.Problems.Count == 0) Log("ok", "There was no agentsii in Codex. Nothing to restore.");
            else if (r.Ok) Log("ok", "Codex is back to its original settings.");
            return r;
        }

        static void Done(RestoreResult r, string msg) { r.Done.Add(msg); Log("ok", msg); }
        static void Problem(RestoreResult r, string msg) { r.Ok = false; msg = ProtectText(msg); r.Problems.Add(msg); Log("warn", msg); }

        static void RemoveEnv(RestoreResult r, string name, EnvironmentVariableTarget scope)
        {
            bool all = scope == EnvironmentVariableTarget.Machine;
            try
            {
                Environment.SetEnvironmentVariable(name, null, scope);
                Done(r, "Removed the " + name + " environment variable" + (all ? " (all users)." : "."));
            }
            catch (Exception e)
            {
                Problem(r, "Could not remove the " + name + " environment variable" + (all ? " for all users" : "") + " (" + e.Message.TrimEnd('.') + ")." +
                    (all ? " Run this app as administrator to remove it." : ""));
            }
        }

        // ---------- config.toml without the agentsii parts ----------
        // Takes out: this setup's header comments, the top-level keys that point Codex at the agentsii models
        // (model_provider = "moha" with its model and reasoning level, and model_catalog_json for moha_models.json),
        // the [model_providers.moha] tables and [profiles.*] tables that use that provider. Everything else, for
        // example folders Codex was told to trust, stays as written. Values that span lines are kept whole.

        class TomlItem
        {
            public int Kind;            // 0 blank or comment, 1 table header, 2 key = value
            public int Start, End;      // line indexes, End included
            public List<string> Path;   // header: table path; key = value: key path
            public string Value = "";   // key = value on one line: the value, without a comment
            public List<string> Table;  // key = value: the table it is in (empty: top level)
        }

        class TomlState { public string Ml; public int Depth; }

        // Moves the state over one line: open multi-line strings and arrays carry on to the next line.
        static void TomlScanLine(string line, TomlState st)
        {
            int i = 0, n = line.Length;
            while (i < n)
            {
                if (st.Ml != null)
                {
                    int e = line.IndexOf(st.Ml, i, StringComparison.Ordinal);
                    if (e < 0) return;
                    if (st.Ml[0] == '"')
                    {
                        int bs = 0;
                        for (int j = e - 1; j >= i && line[j] == '\\'; j--) bs++;
                        if (bs % 2 == 1) { i = e + 1; continue; }
                    }
                    i = e + 3;
                    while (i < n && line[i] == st.Ml[0]) i++;
                    st.Ml = null;
                    continue;
                }
                char c = line[i];
                if (c == '#') return;
                if (c == '"' || c == '\'')
                {
                    if (i + 2 < n && line[i + 1] == c && line[i + 2] == c) { st.Ml = new string(c, 3); i += 3; continue; }
                    i++;
                    while (i < n)
                    {
                        if (c == '"' && line[i] == '\\') { i += 2; continue; }
                        if (line[i] == c) { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '[') st.Depth++;
                else if (c == ']' && st.Depth > 0) st.Depth--;
                i++;
            }
        }

        // Reads a dotted key ("a.'b c'.\"d\"") from s at i up to the stop character outside quotes.
        static List<string> TomlKeyPath(string s, ref int i, char stop)
        {
            var parts = new List<string>();
            var cur = new StringBuilder();
            int n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (c == stop) break;
                if (c == '"')
                {
                    i++;
                    while (i < n && s[i] != '"')
                    {
                        if (s[i] == '\\' && i + 1 < n)
                        {
                            char x = s[i + 1];
                            if (x == 'n') cur.Append('\n'); else if (x == 't') cur.Append('\t'); else if (x == 'u' || x == 'U') cur.Append('\\').Append(x); else cur.Append(x);
                            i += 2;
                            continue;
                        }
                        cur.Append(s[i]);
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n && s[i] != '\'') { cur.Append(s[i]); i++; }
                    i++;
                    continue;
                }
                if (c == '.') { parts.Add(cur.ToString().Trim()); cur.Length = 0; i++; continue; }
                if (c == ' ' || c == '\t') { i++; continue; }
                cur.Append(c);
                i++;
            }
            parts.Add(cur.ToString().Trim());
            return parts;
        }

        static List<TomlItem> TomlItems(string[] lines)
        {
            var items = new List<TomlItem>();
            var st = new TomlState();
            var table = new List<string>();
            TomlItem open = null;
            for (int li = 0; li < lines.Length; li++)
            {
                var line = lines[li];
                if (open != null)
                {
                    TomlScanLine(line, st);
                    open.End = li;
                    if (st.Ml == null && st.Depth == 0) open = null;
                    continue;
                }
                var t = line.Trim();
                var it = new TomlItem { Start = li, End = li, Table = table };
                if (t.Length == 0 || t.StartsWith("#")) { it.Kind = 0; items.Add(it); continue; }
                if (t.StartsWith("["))
                {
                    int p = t.StartsWith("[[") ? 2 : 1;
                    it.Kind = 1;
                    it.Path = TomlKeyPath(t, ref p, ']');
                    table = it.Path;
                }
                else
                {
                    int p = 0;
                    it.Kind = 2;
                    it.Path = TomlKeyPath(t, ref p, '=');
                    if (p < t.Length) it.Value = TomlValueText(t.Substring(p + 1));
                }
                items.Add(it);
                TomlScanLine(line, st);
                if (st.Ml != null || st.Depth > 0) open = it;
            }
            return items;
        }

        // A value as written on its line, without a trailing comment (a # outside quotes).
        static string TomlValueText(string v)
        {
            char q = '\0';
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                if (q == '\0')
                {
                    if (c == '#') return v.Substring(0, i).Trim();
                    if (c == '"' || c == '\'') q = c;
                }
                else if (q == '"' && c == '\\') i++;
                else if (c == q) q = '\0';
            }
            return v.Trim();
        }

        static string TomlBareValue(string v)
        {
            v = (v ?? "").Trim();
            if (v.Length >= 2 && (v[0] == '"' || v[0] == '\'') && v[v.Length - 1] == v[0]) return v.Substring(1, v.Length - 2);
            return v;
        }

        static bool PathIs(List<string> p, params string[] want)
        {
            if (p == null || p.Count < want.Length) return false;
            for (int i = 0; i < want.Length; i++) if (p[i] != want[i]) return false;
            return true;
        }

        public static string WithoutAgentsii(string text)
        {
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            var items = TomlItems(lines);
            var drop = new bool[items.Count];

            bool providerIsOurs = false;
            foreach (var it in items)
                if (it.Kind == 2 && it.Table.Count == 0 && PathIs(it.Path, "model_provider") && it.Path.Count == 1 && TomlBareValue(it.Value) == ProviderId)
                    providerIsOurs = true;

            // tables: [model_providers.moha...], and [profiles.x] whose model_provider is ours
            var dropTables = new HashSet<int>();
            for (int a = 0; a < items.Count; a++)
            {
                if (items[a].Kind != 1) continue;
                var p = items[a].Path;
                bool ours = PathIs(p, "model_providers", ProviderId);
                if (!ours && p.Count == 2 && p[0] == "profiles")
                    for (int b = a + 1; b < items.Count && items[b].Kind != 1; b++)
                        if (items[b].Kind == 2 && items[b].Path.Count == 1 && items[b].Path[0] == "model_provider" && TomlBareValue(items[b].Value) == ProviderId) ours = true;
                if (ours) dropTables.Add(a);
            }
            bool inDropped = false;
            for (int a = 0; a < items.Count; a++)
            {
                var it = items[a];
                if (it.Kind == 1) inDropped = dropTables.Contains(a);
                bool d = inDropped;
                if (!d && it.Kind == 2 && it.Table.Count == 0 && it.Path.Count == 1)
                {
                    var k = it.Path[0];
                    if (k == "model_provider" && TomlBareValue(it.Value) == ProviderId) d = true;
                    else if (providerIsOurs && (k == "model" || k == "model_reasoning_effort")) d = true;
                    else if (k == "model_catalog_json" && it.Value.IndexOf("moha_models.json", StringComparison.OrdinalIgnoreCase) >= 0) d = true;
                }
                if (!d && it.Kind == 0 && it.Table.Count == 0)
                {
                    var c = lines[it.Start].Trim();
                    if (c.StartsWith("# Written by agentsii") || c.StartsWith("# Written by codex-refuseless-setup") ||
                        c.StartsWith("# The API key is not in this file.") || c.StartsWith("# Switch models:")) d = true;
                }
                if (d) drop[a] = true;
            }

            // Blank lines between entries: none at the start or the end, one at most in a row. Lines inside a value
            // that spans lines are kept exactly.
            var kept = new List<string>();
            int pendingBlank = 0;
            for (int a = 0; a < items.Count; a++)
            {
                var it = items[a];
                if (drop[a]) continue;
                if (it.Kind == 0 && lines[it.Start].Trim().Length == 0) { if (kept.Count > 0) pendingBlank = 1; continue; }
                if (pendingBlank > 0) { kept.Add(""); pendingBlank = 0; }
                for (int l = it.Start; l <= it.End; l++) kept.Add(lines[l]);
            }
            return kept.Count == 0 ? "" : string.Join("\n", kept) + "\n";
        }

        // Anything left besides blank lines and comments?
        static bool HasTomlContent(string text)
        {
            foreach (var l in (text ?? "").Split('\n'))
            {
                var t = l.Trim();
                if (t.Length > 0 && !t.StartsWith("#")) return true;
            }
            return false;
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
            if (code == 0) return new CheckResult { Ok = true, Msg = "Codex is working on agentsii." };
            if (code == 124) return new CheckResult { Ok = false, Msg = "Codex took too long and did not reply." };
            return new CheckResult { Ok = false, Msg = "Codex could not reply (exit code " + code + "). See the log above." };
        }

        // ---------- Claude Code (build with /define:CLAUDE) ----------

        // The home folder exactly as Claude Code (Node's os.homedir) sees it: %USERPROFILE% on Windows, $HOME elsewhere.
        // .NET's UserProfile folder can differ from %USERPROFILE%, and then Claude Code would not see our settings.
        public static string ClaudeHome
        {
            get
            {
                var h = Env(IsWin ? "USERPROFILE" : "HOME").Trim();
                return h.Length > 0 ? h : HomeDir;
            }
        }

        public static string ClaudeDir
        {
            get
            {
                var d = Env("CLAUDE_CONFIG_DIR");
                if (d.Trim().Length > 0) return d.Trim();
                return Path.Combine(ClaudeHome, ".claude");
            }
        }

        // Claude Code and Claude Desktop want the server root (they add /v1/messages themselves).
        public static string ApiRoot
        {
            get
            {
                var b = BaseUrl.TrimEnd('/');
                if (b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) b = b.Substring(0, b.Length - 3);
                return b;
            }
        }

        public static string PickFast(List<string> models, string chosen)
        {
            foreach (var f in FastPref) if (models.Contains(f)) return f;
            return chosen;
        }

        static string CtxLabel(double ctx)
        {
            if (ctx >= 1000000) return Math.Round(ctx / 1048576.0, 1).ToString(CultureInfo.InvariantCulture) + "M";
            return Math.Round(ctx / 1000.0).ToString(CultureInfo.InvariantCulture) + "K";
        }

        const string DesktopBehavesAs = "claude-sonnet-5";

        static readonly Dictionary<string, string> AnthropicHeaders = new Dictionary<string, string> { { "anthropic-version", "2023-06-01" } };

        static System.Collections.Specialized.OrderedDictionary MessagesBody(string model, int maxTokens)
        {
            var body = new System.Collections.Specialized.OrderedDictionary();
            body["model"] = model;
            body["max_tokens"] = maxTokens;
            var msg = new System.Collections.Specialized.OrderedDictionary();
            msg["role"] = "user";
            msg["content"] = "Reply with just: OK";
            body["messages"] = new object[] { msg };
            return body;
        }

        static ApiResult PostMessages(string key, System.Collections.Specialized.OrderedDictionary body)
        {
            return InvokeApi("POST", ApiRoot + "/v1/messages", key, Json.Serialize(body), 120, AnthropicHeaders);
        }

        static bool Ok2xx(ApiResult r) { return r.Status >= 200 && r.Status < 300; }
        static bool Rejected(ApiResult r) { return r.Status == 400 || r.Status == 422; }

        // A plain Anthropic-format call, the API Claude Code uses.
        public static CheckResult TestMessages(string key, string model)
        {
            var r = PostMessages(key, MessagesBody(model, 512));
            if (Ok2xx(r)) return new CheckResult { Ok = true };
            var e = Explain(r);
            return new CheckResult { Ok = false, Kind = e.Kind, Msg = e.Msg };
        }

        public class Features { public bool Thinking = true; public bool Effort = true; }

        // Claude Code sends thinking {type: adaptive} and output_config.effort for models it does not know.
        // If the provider rejects one of them, setup turns it off in settings.json (CLAUDE_CODE_DISABLE_THINKING,
        // CLAUDE_CODE_EFFORT_LEVEL=auto) so every Claude Code request does not fail. Anything but a 400/422 changes nothing.
        public static Features ProbeFeatures(string key, string model)
        {
            var f = new Features();
            var both = MessagesBody(model, 2048);
            var th = new System.Collections.Specialized.OrderedDictionary(); th["type"] = "adaptive";
            var oc = new System.Collections.Specialized.OrderedDictionary(); oc["effort"] = "low";
            both["thinking"] = th;
            both["output_config"] = oc;
            if (!Rejected(PostMessages(key, both))) return f;
            var t = MessagesBody(model, 2048);
            t["thinking"] = th;
            f.Thinking = !Rejected(PostMessages(key, t));
            var e = MessagesBody(model, 2048);
            e["output_config"] = oc;
            f.Effort = !Rejected(PostMessages(key, e));
            if (f.Thinking && f.Effort) f.Thinking = false; // only the pair is rejected: drop thinking, keep effort
            return f;
        }

        public class ClaudeWriteResult
        {
            public string Settings; public string Backup; public string Desktop; public string Fast;
            public List<string> Removed = new List<string>();
        }

        // Merge Refuseless into ~/.claude/settings.json (the user's other settings stay; the first original is kept as
        // settings.before-agentsii.json) and write a Claude Desktop "Import configuration" file next to it.
        public static ClaudeWriteResult WriteClaudeConfig(string key, List<string> models, string chosen, Dictionary<string, double> ctxBySlug, Features feat)
        {
            var dir = ClaudeDir;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            var res = new ClaudeWriteResult { Settings = file, Fast = PickFast(models, chosen) };

            Dictionary<string, object> root = null;
            if (File.Exists(file))
            {
                var text = File.ReadAllText(file);
                var backup = Path.Combine(dir, "settings.before-agentsii.json");
                if (!File.Exists(backup)) { File.Copy(file, backup); res.Backup = backup; }
                root = Json.Parse(text) as Dictionary<string, object>;
                if (root == null && text.Trim().Length > 0)
                {
                    var bad = Path.Combine(dir, "settings.unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
                    File.Copy(file, bad, true);
                    res.Backup = bad;
                    Log("warn", "Your settings.json could not be read, so a new one was written. The old file is saved as " + bad);
                }
            }
            if (root == null) root = new Dictionary<string, object>();

            object envObj;
            var env = root.TryGetValue("env", out envObj) ? envObj as Dictionary<string, object> : null;
            if (env == null) env = new Dictionary<string, object>();
            // These would send requests somewhere else, send a different key, or pin another model.
            foreach (var k in new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_MODEL", "ANTHROPIC_SMALL_FAST_MODEL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_SUBAGENT_MODEL" })
                if (env.Remove(k)) res.Removed.Add("env." + k);
            env["ANTHROPIC_BASE_URL"] = ApiRoot;
            env["ANTHROPIC_AUTH_TOKEN"] = key;
            env["ANTHROPIC_DEFAULT_OPUS_MODEL"] = chosen;
            env["ANTHROPIC_DEFAULT_SONNET_MODEL"] = chosen;
            env["ANTHROPIC_DEFAULT_FABLE_MODEL"] = chosen;
            env["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = res.Fast;
            env["CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS"] = "1";
            if (feat != null && !feat.Thinking) env["CLAUDE_CODE_DISABLE_THINKING"] = "1"; else env.Remove("CLAUDE_CODE_DISABLE_THINKING");
            if (feat != null && !feat.Effort) env["CLAUDE_CODE_EFFORT_LEVEL"] = "auto";
            else
            {
                object ev;
                if (env.TryGetValue("CLAUDE_CODE_EFFORT_LEVEL", out ev) && "auto".Equals(ev)) env.Remove("CLAUDE_CODE_EFFORT_LEVEL");
            }
            root["env"] = env;
            if (root.Remove("apiKeyHelper")) res.Removed.Add("apiKeyHelper");
            root["model"] = chosen;

            var options = new List<object>();
            foreach (var m in models)
            {
                var parts = new List<string> { "agentsii" };
                double cv;
                if (ctxBySlug != null && ctxBySlug.TryGetValue(m, out cv) && cv > 0) parts.Add(CtxLabel(cv) + " context");
                if (m == res.Fast && m != chosen) parts.Add("used for background tasks");
                var o = new System.Collections.Specialized.OrderedDictionary();
                o["model"] = m;
                o["label"] = m;
                o["description"] = string.Join(" - ", parts);
                options.Add(o);
            }
            var picker = new System.Collections.Specialized.OrderedDictionary();
            picker["options"] = options;
            picker["replaceBuiltInOptions"] = true;
            root["modelPicker"] = picker;
            WriteUtf8NoBom(file, Json.Pretty(root) + "\n");
            return res;
        }

        // ---------- switching Claude Code between the user's Claude account and Refuseless ----------

        // Every settings.json key that setup sets or removes.
        static readonly string[] SwitchEnv = {
            "ANTHROPIC_BASE_URL", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_DEFAULT_OPUS_MODEL", "ANTHROPIC_DEFAULT_SONNET_MODEL",
            "ANTHROPIC_DEFAULT_FABLE_MODEL", "ANTHROPIC_DEFAULT_HAIKU_MODEL", "CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS",
            "CLAUDE_CODE_DISABLE_THINKING", "CLAUDE_CODE_EFFORT_LEVEL",
            "ANTHROPIC_API_KEY", "ANTHROPIC_MODEL", "ANTHROPIC_SMALL_FAST_MODEL", "CLAUDE_CODE_USE_BEDROCK",
            "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_SUBAGENT_MODEL" };
        static readonly string[] SwitchTop = { "model", "modelPicker", "apiKeyHelper" };

        public static string ClaudeSwitchFile { get { return Path.Combine(ClaudeDir, "settings.agentsii.json"); } }

        static Dictionary<string, object> ReadJsonObject(string file)
        {
            try { if (File.Exists(file)) return Json.Parse(File.ReadAllText(file)) as Dictionary<string, object>; }
            catch { }
            return null;
        }

        // Copy the switch keys from one settings object to another: a key the source lacks is removed.
        static void CopySwitchKeys(Dictionary<string, object> from, Dictionary<string, object> to)
        {
            var fenv = (from == null ? null : Json.Get(from, "env")) as Dictionary<string, object>;
            var tenv = Json.Get(to, "env") as Dictionary<string, object>;
            if (tenv == null) tenv = new Dictionary<string, object>();
            foreach (var k in SwitchEnv)
            {
                object v;
                if (fenv != null && fenv.TryGetValue(k, out v)) tenv[k] = v; else tenv.Remove(k);
            }
            if (tenv.Count > 0) to["env"] = tenv; else to.Remove("env");
            foreach (var k in SwitchTop)
            {
                object v;
                if (from != null && from.TryGetValue(k, out v)) to[k] = v; else to.Remove(k);
            }
        }

        public static bool ClaudeCodeOnRefuseless()
        {
            var root = ReadJsonObject(Path.Combine(ClaudeDir, "settings.json"));
            var url = Json.Get(Json.Get(root, "env"), "ANTHROPIC_BASE_URL") as string;
            return url != null && url.TrimEnd('/').Equals(ApiRoot, StringComparison.OrdinalIgnoreCase);
        }

        // Account: keep setup's values in settings.agentsii.json, then put back what settings.json had before setup
        // (or remove the keys), so Claude Code uses the account it is signed in with (/login). Refuseless: put the kept
        // values back. Other settings stay. Returns false when there is nothing to switch.
        public static bool SwitchClaudeCode(bool refuseless)
        {
            var file = Path.Combine(ClaudeDir, "settings.json");
            var root = ReadJsonObject(file);
            if (refuseless)
            {
                var kept = ReadJsonObject(ClaudeSwitchFile);
                if (kept == null) return false;
                if (root == null) root = new Dictionary<string, object>();
                CopySwitchKeys(kept, root);
            }
            else
            {
                if (root == null || !ClaudeCodeOnRefuseless()) return false;
                var kept = new Dictionary<string, object>();
                CopySwitchKeys(root, kept);
                WriteUtf8NoBom(ClaudeSwitchFile, Json.Pretty(kept) + "\n");
                CopySwitchKeys(ReadJsonObject(Path.Combine(ClaudeDir, "settings.before-agentsii.json")), root);
            }
            WriteUtf8NoBom(file, Json.Pretty(root) + "\n");
            return true;
        }

        public class SwitchResult { public bool Desktop, DesktopRestarted, Code, BridgeOk = true; }

        // "Use my Claude account" / "Switch back to agentsii" for Claude Code (the claude command). The Claude apps need
        // no switch: Claude (agentsii) always uses the agentsii models and the user's own Claude app their account.
        // An older setup did put Refuseless into the user's own Claude app: "account" takes that out (Desktop).
        public static SwitchResult SwitchClaude(bool refuseless)
        {
            var r = new SwitchResult();
            if (refuseless) { if (ClaudeCopy.Installed) r.BridgeOk = Bridge.EnsureRunning(); }
            else if (DesktopApp.Installed())
            {
                r.Desktop = DesktopApp.Remove(true) > 0;
                r.DesktopRestarted = DesktopApp.Restarted;
            }
            r.Code = SwitchClaudeCode(refuseless);
            Log("info", "Switched Claude Code to " + (refuseless ? "agentsii" : "the Claude account") + ": " +
                (r.Code ? "switched" : "unchanged") + (r.Desktop ? "; your own Claude app is back on your account" : "") +
                (r.BridgeOk ? "" : "; the bridge did not start") + ".");
            return r;
        }

        // true: Claude Code (or, from an older setup, the user's own Claude app) is on Refuseless now. false: it is on the
        // account and can go back to Refuseless. null: nothing to switch.
        public static bool? ClaudeOnRefuseless()
        {
            if (ClaudeCodeOnRefuseless() || DesktopApp.Applied()) return true;
            if (File.Exists(ClaudeSwitchFile)) return false;
            return null;
        }

        // The Claude Desktop configuration (third-party inference, gateway): written into Claude (agentsii), and also
        // saved as a file the user can import into a Claude app by hand (Developer menu) if the copy cannot be made.
        // Claude Desktop only accepts model names that look like Anthropic models (claude-...) and rejects names
        // containing glm, deepseek, kimi, qwen and the like. So each Refuseless model is listed under a Claude-style
        // route name, and the app talks to the local agentsii bridge, which swaps the real model ID back in.
        // labelOverride is what the model menu shows.
        public const string DesktopFileName = "claude-desktop-agentsii.json";
        const string OlderDesktopFileName = "claude-desktop-refuseless.json"; // its name in older versions of this setup

        public static string WriteDesktopFile(string key, List<string> models, string chosen, string fast, string baseUrl, Dictionary<string, string> routes)
        {
            var path = Path.Combine(ClaudeDir, DesktopFileName);
            WriteUtf8NoBom(path, Json.Pretty(DesktopConfig(key, models, chosen, fast, baseUrl, routes)) + "\n");
            try { var older = Path.Combine(ClaudeDir, OlderDesktopFileName); if (File.Exists(older)) File.Delete(older); } catch { }
            return path;
        }

        public static System.Collections.Specialized.OrderedDictionary DesktopConfig(string key, List<string> models, string chosen, string fast, string baseUrl, Dictionary<string, string> routes)
        {
            var desk = new System.Collections.Specialized.OrderedDictionary();
            desk["inferenceProvider"] = "gateway";
            desk["inferenceCredentialKind"] = "static"; // the window marks it required; without it the import still asks for it
            desk["inferenceGatewayBaseUrl"] = baseUrl;
            desk["inferenceGatewayApiKey"] = key;
            desk["inferenceGatewayAuthScheme"] = "bearer";
            var im = new List<object>();
            foreach (var m in models)
            {
                var o = new System.Collections.Specialized.OrderedDictionary();
                o["name"] = routes[m];
                o["labelOverride"] = m;
                o["behavesAs"] = DesktopBehavesAs;
                if (m == chosen) o["anthropicFamilyTier"] = "sonnet";
                else if (m == fast) o["anthropicFamilyTier"] = "haiku";
                im.Add(o);
            }
            desk["inferenceModels"] = im;
            desk["modelDiscoveryEnabled"] = false;
            // Auto mode's safety check would run on a Refuseless model instead of Claude: keep it off.
            desk["autoModeEnabled"] = false;
            return desk;
        }

        // Installs the local bridge for Claude (agentsii) and checks a real call through it. Returns the bridge URL.
        // running: the bridge answers. ok: a real call through it worked too.
        static string SetupDesktopBridge(string key, List<string> models, string chosen, string fast, Features f, Dictionary<string, string> routes, out bool running, out bool ok)
        {
            running = false; ok = false;
            var bc = new BridgeConfig { Upstream = ApiRoot, Default = chosen, Fast = fast, DropThinking = !f.Thinking, DropEffort = !f.Effort };
            foreach (var m in models) { bc.Routes[routes[m]] = m; bc.Labels[routes[m]] = m; }
            string err;
            var url = Bridge.Install(bc, out err);
            if (err != null) { Log("warn", "Bridge for " + ClaudeCopy.AppName + ": " + err); if (!IsWin) return url; }
            if (!Bridge.WaitHealthy(bc.Port, 20)) { Log("warn", "The bridge for " + ClaudeCopy.AppName + " did not start (" + url + "). Claude Code is not affected."); return url; }
            running = true;
            Log("ok", "The bridge for " + ClaudeCopy.AppName + " is running on " + url + " (starts automatically when you sign in to Windows)");
            var r = InvokeApi("POST", url + "/v1/messages", key, Json.Serialize(MessagesBody(routes[chosen], 512)), 120, AnthropicHeaders, true);
            if (Ok2xx(r)) { ok = true; Log("ok", "Bridge test: " + routes[chosen] + " -> " + chosen + " replied through the bridge"); }
            else Log("warn", "Bridge test failed: " + Explain(r).Msg);
            return url;
        }

        public static CheckResult ClaudeSelfTest(string model)
        {
            var claude = ClaudeCmd();
            if (claude == null) return new CheckResult { Ok = false, Msg = "Claude Code was not found." };
            var td = Path.Combine(TempDir, "agentsii-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(td);
            int code = RunLogged(claude, new[] { "-p", "Reply with exactly: OK", "--model", model }, 180, td, true);
            try { Directory.Delete(td, true); } catch { }
            if (code == 0) return new CheckResult { Ok = true, Msg = "Claude Code is working on agentsii." };
            if (code == 124) return new CheckResult { Ok = false, Msg = "Claude Code took too long and did not reply." };
            return new CheckResult { Ok = false, Msg = "Claude Code could not reply (exit code " + code + "). See the log above." };
        }

        // copy: the files of Claude (agentsii), from the first step. toolOk: Node.js and Claude Code are installed.
        static SetupResult SetupClaude(string key, List<string> ordered, string chosen, Dictionary<string, double> ctxBySlug,
            ClaudeCopy.PrepareResult copy, bool toolOk, SetupResult result)
        {
            // Claude Code's settings are written even if Claude Code could not be installed: they are ready once it is.
            var w = WriteClaudeConfig(key, ordered, chosen, ctxBySlug, null);
            if (w.Backup != null) Log("info", "Saved a copy of your previous settings: " + w.Backup);
            foreach (var r in w.Removed) Log("info", "Removed " + r + " from settings.json (it would bypass agentsii).");
            Log("ok", "Wrote Claude Code settings (key included) to: " + w.Settings);
            Log("ok", "Added " + ordered.Count + " model(s) to the /model list. Default: " + chosen + ", background tasks: " + w.Fast);
            if (Env("ANTHROPIC_API_KEY").Length > 0 || Env("CLAUDE_CODE_USE_BEDROCK").Length > 0 || Env("CLAUDE_CODE_USE_VERTEX").Length > 0)
                Log("warn", "ANTHROPIC_API_KEY or a cloud-provider variable is set in your Windows environment. settings.json now overrides what it can, but remove that variable if Claude Code still asks you to log in.");
            Progress("config", "done", chosen);
            result.Fast = w.Fast;

            Progress("test", "running", "");
            Log("info", "Testing " + chosen + " (Anthropic Messages API)...");
            var t = TestMessages(key, chosen);
            var f = new Features();
            if (t.Ok)
            {
                Log("ok", "agentsii replied on " + chosen);
                f = ProbeFeatures(key, chosen);
                if (!f.Thinking || !f.Effort)
                {
                    if (!f.Thinking) Log("warn", "agentsii rejected Claude Code's reasoning setting for this model. Turned it off (CLAUDE_CODE_DISABLE_THINKING).");
                    if (!f.Effort) Log("warn", "agentsii rejected Claude Code's effort setting for this model. Turned it off (CLAUDE_CODE_EFFORT_LEVEL=auto).");
                    WriteClaudeConfig(key, ordered, chosen, ctxBySlug, f);
                }
            }
            else Log("warn", "Test call failed: " + t.Msg);

            // The local bridge that Claude (agentsii) talks to, and a backup import file.
            var routes = Bridge.MakeRoutes(ordered);
            bool bridgeRunning, bridgeOk;
            var bridgeUrl = SetupDesktopBridge(key, ordered, chosen, w.Fast, f, routes, out bridgeRunning, out bridgeOk);
            result.DesktopFile = WriteDesktopFile(key, ordered, chosen, w.Fast, bridgeUrl, routes);
            if (bridgeOk) result.Bridge = bridgeUrl;
            Log("info", "Wrote a backup import file for a Claude app: " + result.DesktopFile);

            // Claude (agentsii): its own configuration (no Developer mode, no import for the user) and its shortcuts.
            string copyProblem = copy != null && copy.Ok ? null : (copy == null || copy.Error == null ? ClaudeCopy.AppName + " could not be made." : copy.Error);
            if (copyProblem == null)
            {
                result.CopyVersion = copy.Version ?? "";
                try
                {
                    bool reopen = ClaudeCopy.WasRunning || ClaudeCopy.IsRunning();
                    ClaudeCopy.Close(); // it reads its configuration only at start
                    ClaudeCopy.WriteConfig(DesktopConfig(key, ordered, chosen, w.Fast, bridgeUrl, routes));
                    Log("ok", ClaudeCopy.AppName + " is set up: " + ClaudeCopy.ThirdPartyDir);
                    var links = ClaudeCopy.MakeShortcuts();
                    foreach (var l in links) Log("ok", "Shortcut: " + l);
                    ClaudeCopy.GuardRunKey();
                    if (!bridgeRunning) copyProblem = "The bridge for " + ClaudeCopy.AppName + " did not start. Run this setup again.";
                    else if (links.Count == 0) copyProblem = "The shortcuts for " + ClaudeCopy.AppName + " could not be created.";
                    else result.CopyReady = true;
                    if (reopen && ClaudeCopy.Start()) Log("ok", "Opened " + ClaudeCopy.AppName + " again with your models.");
                }
                catch (Exception e)
                {
                    copyProblem = "Could not finish " + ClaudeCopy.AppName + ": " + e.Message;
                    Log("warn", copyProblem);
                }
            }
            // An older version of this setup put Refuseless into the user's own Claude app. Claude (agentsii) does that
            // job now: give the user's own app back to their account.
            if (result.CopyReady && DesktopApp.Installed())
            {
                try
                {
                    if (DesktopApp.Remove(true) > 0)
                        Log("ok", "Your own Claude app is back on your Claude account" + (DesktopApp.Restarted ? " (restarted)" : "") +
                            ". Your agentsii models are now in " + ClaudeCopy.AppName + ".");
                }
                catch (Exception e) { Log("warn", "Could not take the older agentsii setup out of your own Claude app: " + e.Message); }
            }

            CheckResult c = null;
            if (toolOk)
            {
                Log("info", "Testing Claude Code itself...");
                c = ClaudeSelfTest(chosen);
                if (c.Ok) Log("ok", c.Msg); else Log("warn", c.Msg);
            }

            result.Ok = toolOk || result.CopyReady;
            result.Default = chosen;
            result.Models = ordered;
            result.Tested = t.Ok && c != null && c.Ok;
            Progress("test", result.Tested ? "done" : "warn", "");
            var problems = new List<string>();
            if (!t.Ok) problems.Add(t.Msg);
            if (!toolOk) problems.Add(result.Message); // Node.js or Claude Code could not be installed (from Setup)
            else if (!c.Ok) problems.Add(c.Msg);
            if (copyProblem != null) problems.Add(copyProblem);
            result.Message = string.Join(" ", problems.Where(p => !string.IsNullOrEmpty(p)));
            return result;
        }

        // ---------- full setup ----------

        public static SetupResult Setup(string key, string chosen, List<string> models, Dictionary<string, double> ctxBySlug)
        {
            key = CleanKey(key);
            AddSecret(key);
            var result = new SetupResult();

            // Claude, first: a separate copy of the Claude app, "Claude (agentsii)". The user's own Claude app, signed in to
            // their account, is never changed.
            ClaudeCopy.PrepareResult copy = null;
            if (Brand.Claude)
            {
                Progress("desktop", "running", "");
                copy = ClaudeCopy.Prepare();
                Progress("desktop", copy.Ok ? "done" : "warn", copy.Label);
            }

            // Node.js and the CLI. In the Claude build their failure does not stop the setup: Claude (agentsii) needs neither.
            bool toolOk = false;
            Progress("node", "running", "");
            if (!EnsureNode())
            {
                Progress("node", "error", "");
                result.Message = "Node.js could not be installed.";
                if (!Brand.Claude) return result;
                Progress(Brand.CliId, "error", "");
                Log("warn", "Without Node.js, Claude Code is skipped. " + ClaudeCopy.AppName + " does not need it.");
            }
            else
            {
                Progress("node", "done", NodeVer());
                Progress(Brand.CliId, "running", "");
                if (!EnsureCli())
                {
                    Progress(Brand.CliId, "error", "");
                    result.Message = Brand.Tool + " could not be installed.";
                    if (!Brand.Claude) return result;
                }
                else
                {
                    toolOk = true;
                    Progress(Brand.CliId, "done", TestToolWorks() ?? "");
                }
            }

            Progress("config", "running", "");
            if (models == null || models.Count == 0)
            {
                var m = GetRefuselessModels(key);
                models = m.Models; ctxBySlug = m.Ctx;
            }
            if (models.Count == 0) models = Known.ToList();
            if (string.IsNullOrEmpty(chosen) || !models.Contains(chosen)) chosen = models[0];
            var ordered = new List<string> { chosen };
            ordered.AddRange(models.Where(m => m != chosen));
            if (Brand.Claude) return SetupClaude(key, ordered, chosen, ctxBySlug, copy, toolOk, result);
            var w = WriteCodexConfig(key, ordered, chosen, ctxBySlug);
            Log("ok", "Wrote settings to: " + w.Config);
            Log("ok", "Saved the API key securely to: " + w.Key);
            Log("ok", "Added " + ordered.Count + " model(s) to Codex. Default: " + chosen);
            Progress("config", "done", chosen);

            Progress("test", "running", "");
            Log("info", "Testing " + chosen + " (Responses API)...");
            var t = TestResponses(key, chosen);
            if (t.Ok) Log("ok", "agentsii replied on " + chosen); else Log("warn", "Test call failed: " + t.Msg);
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
