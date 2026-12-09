// agentsii Claude bridge -- a small local relay for the Claude desktop app.
// Claude Desktop (third-party inference, gateway mode) only accepts model names that look like Anthropic models
// ("claude-..."), and it rejects names such as glm, deepseek, kimi or qwen. So the Desktop import file lists each
// Refuseless model under a Claude-style route name (claude-sonnet-agentsii-NNNN), points Claude Desktop at this relay on
// 127.0.0.1, and the relay puts the real Refuseless model ID back into each request before forwarding it.
// The relay stores no key: Claude Desktop sends the user's key with every request and the relay passes it on.
// Runs as "agentsii-bridge.exe --bridge" (started at sign-in from HKCU\...\Run). C# 5, .NET Framework 4.8.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Agentsii
{
    public class BridgeConfig
    {
        public int Port = Bridge.DefaultPort;
        public string Upstream = "https://api.refuseless.com";
        public string Default = "";
        public string Fast = "";
        public bool DropThinking;
        public bool DropEffort;
        public Dictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public static class Bridge
    {
        public const int DefaultPort = 47821;
        public const string ExeName = "agentsii-bridge.exe";
        public const string ProcName = "agentsii-bridge";
        public const string RunValue = "agentsii Claude bridge";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string Dir
        {
            get
            {
                var d = Environment.GetEnvironmentVariable("AGENTSII_BRIDGE_DIR");
                if (!string.IsNullOrEmpty(d) && d.Trim().Length > 0) return Path.GetFullPath(d.Trim());
                // %LOCALAPPDATA% first: GetFolderPath returns "" when the folder is missing, which would make a relative path.
                var la = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(la) || la.Trim().Length == 0)
                    la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
                if (string.IsNullOrEmpty(la)) la = Path.Combine(Engine.ClaudeHome, Engine.IsWin ? @"AppData\Local" : ".local/share");
                return Path.GetFullPath(Path.Combine(la.Trim(), "agentsii"));
            }
        }

        public static string ConfigFile { get { return Path.Combine(Dir, "bridge.json"); } }
        public static string LogFile { get { return Path.Combine(Dir, "bridge.log"); } }
        public static string ExePath { get { return Path.Combine(Dir, ExeName); } }
        public static string Url(int port) { return "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture); }

        // ---------- names ----------

        // A stable Claude-style route name per Refuseless model, like claude-sonnet-agentsii-4821: the same model always
        // gets the same name, so an older Desktop import keeps working after setup runs again. It names the Claude
        // family but no model version (Anthropic's docs: a routing alias "without a version", plus behavesAs), and
        // after "agentsii-" there are only digits, so none of the words Claude Desktop rejects can appear in it.
        public const string RoutePrefix = "claude-sonnet-agentsii-";

        public static Dictionary<string, string> MakeRoutes(IEnumerable<string> models)
        {
            var res = new Dictionary<string, string>(StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in models)
            {
                if (res.ContainsKey(m)) continue;
                uint h = 2166136261;
                foreach (char ch in m) { h ^= ch; h *= 16777619; }
                int n = (int)(h % 9000) + 1000;
                string name;
                while (true)
                {
                    name = RoutePrefix + n.ToString(CultureInfo.InvariantCulture);
                    if (used.Add(name)) break;
                    n = n >= 9999 ? 1000 : n + 1;
                }
                res[m] = name;
            }
            return res;
        }

        public static string MapModel(string m, BridgeConfig c)
        {
            if (string.IsNullOrEmpty(m)) return m;
            string v;
            if (c.Routes.TryGetValue(m, out v)) return v;
            var b = Regex.Replace(m, @"\[[^\]]*\]$", "");
            if (c.Routes.TryGetValue(b, out v)) return v;
            var l = b.ToLowerInvariant();
            bool claudeLike = l.StartsWith("claude") || l.StartsWith("anthropic/") || l.Contains("sonnet") || l.Contains("opus") || l.Contains("haiku") || l.Contains("fable");
            if (!claudeLike) return m; // a real Refuseless ID: pass it through
            if (l.Contains("haiku") && c.Fast.Length > 0) return c.Fast;
            return c.Default.Length > 0 ? c.Default : m;
        }

        // ---------- config ----------

        public static void SaveConfig(BridgeConfig c)
        {
            Directory.CreateDirectory(Dir);
            var o = new System.Collections.Specialized.OrderedDictionary();
            o["port"] = c.Port;
            o["upstream"] = c.Upstream;
            o["default"] = c.Default;
            o["fast"] = c.Fast;
            o["dropThinking"] = c.DropThinking;
            o["dropEffort"] = c.DropEffort;
            var r = new System.Collections.Specialized.OrderedDictionary();
            foreach (var kv in c.Routes) r[kv.Key] = kv.Value;
            o["routes"] = r;
            var lb = new System.Collections.Specialized.OrderedDictionary();
            foreach (var kv in c.Labels) lb[kv.Key] = kv.Value;
            o["labels"] = lb;
            File.WriteAllText(ConfigFile, Json.Pretty(o) + "\n", new UTF8Encoding(false));
        }

        public static BridgeConfig LoadConfig()
        {
            var c = new BridgeConfig();
            if (!File.Exists(ConfigFile)) return c;
            var j = Json.Parse(File.ReadAllText(ConfigFile)) as IDictionary<string, object>;
            if (j == null) return c;
            object v;
            if (j.TryGetValue("port", out v)) { try { c.Port = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { } }
            if (j.TryGetValue("upstream", out v) && v is string && ((string)v).Length > 0) c.Upstream = ((string)v).TrimEnd('/');
            if (j.TryGetValue("default", out v) && v is string) c.Default = (string)v;
            if (j.TryGetValue("fast", out v) && v is string) c.Fast = (string)v;
            if (j.TryGetValue("dropThinking", out v) && v is bool) c.DropThinking = (bool)v;
            if (j.TryGetValue("dropEffort", out v) && v is bool) c.DropEffort = (bool)v;
            var r = Json.Get(j, "routes") as IDictionary<string, object>;
            if (r != null) foreach (var kv in r) if (kv.Value is string) c.Routes[kv.Key] = (string)kv.Value;
            var lb = Json.Get(j, "labels") as IDictionary<string, object>;
            if (lb != null) foreach (var kv in lb) if (kv.Value is string) c.Labels[kv.Key] = (string)kv.Value;
            return c;
        }

        // ---------- install (called by setup) ----------

        public static bool PortFree(int port)
        {
            TcpListener l = null;
            try { l = new TcpListener(IPAddress.Loopback, port); l.Start(); return true; }
            catch { return false; }
            finally { if (l != null) try { l.Stop(); } catch { } }
        }

        public static void StopRunning()
        {
            foreach (var p in Process.GetProcessesByName(ProcName))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
        }

        static int PickPort(int preferred)
        {
            var env = Environment.GetEnvironmentVariable("AGENTSII_BRIDGE_PORT");
            int ep;
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, out ep) && ep > 0) return ep;
            if (preferred > 0 && PortFree(preferred)) return preferred;
            for (int p = DefaultPort; p < DefaultPort + 40; p++) if (PortFree(p)) return p;
            return DefaultPort;
        }

        // Installs (or updates) the relay: copies this program to %LOCALAPPDATA%\agentsii\agentsii-bridge.exe, writes
        // bridge.json, starts it now and at every sign-in (HKCU Run, no admin rights). Returns the relay URL.
        public static string Install(BridgeConfig c, out string error)
        {
            error = null;
            StopRunning();
            Directory.CreateDirectory(Dir);
            var old = LoadConfig();
            c.Port = PickPort(old.Port);
            SaveConfig(c);
            if (!Engine.IsWin) { error = "The bridge starts automatically only on Windows."; return Url(c.Port); }

            var self = Process.GetCurrentProcess().MainModule.FileName;
            Exception last = null;
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    // Written fresh instead of File.Copy, which would also copy the download mark (Zone.Identifier)
                    // and make Windows show its "unknown app" check each time the hidden bridge starts.
                    if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase))
                        File.WriteAllBytes(ExePath, File.ReadAllBytes(self));
                    last = null;
                    break;
                }
                catch (Exception e) { last = e; Thread.Sleep(500); }
            }
            if (last != null) { error = "Could not copy the bridge: " + last.Message; return Url(c.Port); }

            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    k.SetValue(RunValue, "\"" + ExePath + "\" --bridge");
            }
            catch (Exception e) { error = "Could not add the bridge to sign-in: " + e.Message; }

            try
            {
                var psi = new ProcessStartInfo(ExePath, "--bridge");
                psi.UseShellExecute = true; // no inherited handles from the setup process
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Dir;
                Process.Start(psi);
            }
            catch (Exception e) { error = "Could not start the bridge: " + e.Message; }
            return Url(c.Port);
        }

        public static bool WaitHealthy(int port, int seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(Url(port) + "/agentsii/health");
                    req.Timeout = 2000;
                    req.Proxy = null;
                    using (var r = (HttpWebResponse)req.GetResponse())
                        if ((int)r.StatusCode == 200) return true;
                }
                catch { }
                Thread.Sleep(300);
            }
            return false;
        }

        // Start the installed bridge if it does not answer (used when switching Claude back to Refuseless).
        public static bool EnsureRunning()
        {
            var c = LoadConfig();
            if (WaitHealthy(c.Port, 1)) return true;
            if (!Engine.IsWin || !File.Exists(ExePath)) return false;
            try
            {
                var psi = new ProcessStartInfo(ExePath, "--bridge");
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Dir;
                Process.Start(psi);
            }
            catch { return false; }
            return WaitHealthy(c.Port, 15);
        }

        // "--remove-bridge": stop it, remove it from sign-in, delete its folder and take the setup out of Claude Desktop.
        public static int Remove()
        {
            StopRunning();
            try { DesktopApp.Remove(); } catch { }
            if (Engine.IsWin)
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                        if (k != null) k.DeleteValue(RunValue, false);
                }
                catch { }
            }
            for (int i = 0; i < 5; i++)
            {
                try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); break; }
                catch { Thread.Sleep(500); }
            }
            return 0;
        }

        // ---------- the relay ----------

        static readonly object LogLock = new object();
        static BridgeConfig cfg;
        static DateTime cfgTime;

        static void BLog(string msg)
        {
            try
            {
                lock (LogLock)
                {
                    var f = LogFile;
                    var fi = new FileInfo(f);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        var old = Path.Combine(Dir, "bridge.old.log");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(f, old);
                    }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + Engine.ProtectText(msg) + "\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        static BridgeConfig Cfg()
        {
            try
            {
                var t = File.Exists(ConfigFile) ? File.GetLastWriteTimeUtc(ConfigFile) : DateTime.MinValue;
                if (cfg == null || t != cfgTime) { cfg = LoadConfig(); cfgTime = t; }
            }
            catch { if (cfg == null) cfg = new BridgeConfig(); }
            return cfg;
        }

        public static int Run()
        {
            ServicePointManager.DefaultConnectionLimit = 64;
            ServicePointManager.Expect100Continue = false;
            var c = Cfg();
            var portEnv = Environment.GetEnvironmentVariable("AGENTSII_BRIDGE_PORT");
            int port = c.Port, pe;
            if (!string.IsNullOrEmpty(portEnv) && int.TryParse(portEnv, out pe) && pe > 0) port = pe;
            bool created;
            instanceMutex = new Mutex(true, "Local\\agentsii-claude-bridge-" + port.ToString(CultureInfo.InvariantCulture), out created);
            if (!created) return 0; // already running
            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start(64);
            }
            catch (Exception e) { BLog("Could not listen on 127.0.0.1:" + port + ": " + e.Message); return 1; }
            BLog("agentsii bridge " + AppInfo.Version + " listening on " + Url(port) + " -> " + c.Upstream + " (" + c.Routes.Count + " models)");
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (Exception e) { BLog("accept failed: " + e.Message); Thread.Sleep(200); continue; }
                ThreadPool.QueueUserWorkItem(o => Handle((TcpClient)o), client);
            }
        }

#pragma warning disable 414
        static Mutex instanceMutex; // held for the life of the process: one relay per port
#pragma warning restore 414

        class Req
        {
            public string Method = "", Target = "", Path = "";
            public List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
            public byte[] Body = new byte[0];
            public string H(string name)
            {
                foreach (var kv in Headers) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                return null;
            }
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 65536) throw new IOException("header line too long");
            }
            return sb.ToString();
        }

        static byte[] ReadExact(Stream s, int n)
        {
            var buf = new byte[n];
            int read = 0;
            while (read < n)
            {
                int k = s.Read(buf, read, n - read);
                if (k <= 0) throw new IOException("connection closed while reading the body");
                read += k;
            }
            return buf;
        }

        static Req ReadRequest(Stream s)
        {
            var line = ReadLine(s);
            if (string.IsNullOrEmpty(line)) return null;
            var parts = line.Split(' ');
            if (parts.Length < 2) return null;
            var r = new Req { Method = parts[0].ToUpperInvariant(), Target = parts[1] };
            int q = r.Target.IndexOf('?');
            r.Path = q >= 0 ? r.Target.Substring(0, q) : r.Target;
            int count = 0;
            while (true)
            {
                var h = ReadLine(s);
                if (h == null || h.Length == 0) break;
                if (++count > 200) throw new IOException("too many headers");
                int c = h.IndexOf(':');
                if (c > 0) r.Headers.Add(new KeyValuePair<string, string>(h.Substring(0, c).Trim(), h.Substring(c + 1).Trim()));
            }
            if (string.Equals(r.H("Expect"), "100-continue", StringComparison.OrdinalIgnoreCase))
            {
                var cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                s.Write(cont, 0, cont.Length);
            }
            var te = r.H("Transfer-Encoding");
            if (te != null && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var ms = new MemoryStream();
                while (true)
                {
                    var sz = ReadLine(s);
                    if (sz == null) break;
                    int semi = sz.IndexOf(';');
                    if (semi >= 0) sz = sz.Substring(0, semi);
                    int n = int.Parse(sz.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    if (n == 0) { while (!string.IsNullOrEmpty(ReadLine(s))) { } break; }
                    var chunk = ReadExact(s, n);
                    ms.Write(chunk, 0, n);
                    ReadLine(s);
                }
                r.Body = ms.ToArray();
            }
            else
            {
                var cl = r.H("Content-Length");
                int n;
                if (cl != null && int.TryParse(cl, out n) && n > 0) r.Body = ReadExact(s, n);
            }
            return r;
        }

        static readonly HashSet<string> SkipReqHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Host", "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authorization", "Transfer-Encoding", "Content-Length",
            "Expect", "Accept-Encoding", "TE", "Upgrade", "Origin", "Referer", "Date", "Range", "If-Modified-Since" };

        static readonly HashSet<string> SkipRespHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Connection", "Keep-Alive", "Transfer-Encoding", "Proxy-Connection", "Upgrade", "Access-Control-Allow-Origin",
            "Access-Control-Allow-Headers", "Access-Control-Allow-Methods" };

        static void WriteHead(Stream s, int status, string reason, IEnumerable<KeyValuePair<string, string>> headers, Req r)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(string.IsNullOrEmpty(reason) ? "OK" : reason).Append("\r\n");
            foreach (var kv in headers) sb.Append(kv.Key).Append(": ").Append(kv.Value.Replace("\r", "").Replace("\n", "")).Append("\r\n");
            // Claude Desktop calls from its main process; these only matter if a page in the app calls the relay.
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            var acrh = r != null ? r.H("Access-Control-Request-Headers") : null;
            sb.Append("Access-Control-Allow-Headers: ").Append(string.IsNullOrEmpty(acrh) ? "authorization, content-type, x-api-key, anthropic-version, anthropic-beta" : acrh).Append("\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, HEAD, OPTIONS\r\n");
            sb.Append("Connection: close\r\n\r\n");
            var b = Encoding.UTF8.GetBytes(sb.ToString());
            s.Write(b, 0, b.Length);
        }

        static void SendJson(Stream s, Req r, int status, string reason, string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            WriteHead(s, status, reason, new[] {
                new KeyValuePair<string, string>("Content-Type", "application/json"),
                new KeyValuePair<string, string>("Content-Length", body.Length.ToString(CultureInfo.InvariantCulture)) }, r);
            if (r == null || r.Method != "HEAD") s.Write(body, 0, body.Length);
        }

        static string ErrorJson(string type, string msg)
        {
            return "{\"type\":\"error\",\"error\":{\"type\":" + Json.Quote(type) + ",\"message\":" + Json.Quote(msg) + "}}";
        }

        static string ModelsJson(BridgeConfig c)
        {
            var data = new List<object>();
            foreach (var kv in c.Routes)
            {
                var o = new System.Collections.Specialized.OrderedDictionary();
                string label;
                o["type"] = "model";
                o["id"] = kv.Key;
                o["display_name"] = c.Labels.TryGetValue(kv.Key, out label) ? label : kv.Value;
                o["created_at"] = "2026-01-01T00:00:00Z";
                data.Add(o);
            }
            var res = new System.Collections.Specialized.OrderedDictionary();
            res["data"] = data;
            res["has_more"] = false;
            res["first_id"] = c.Routes.Count > 0 ? (object)c.Routes.Keys.First() : null;
            res["last_id"] = c.Routes.Count > 0 ? (object)c.Routes.Keys.Last() : null;
            return Json.Serialize(res);
        }

        static void Handle(TcpClient client)
        {
            using (client)
            {
                Stream s = null;
                Req r = null;
                try
                {
                    client.NoDelay = true;
                    s = client.GetStream();
                    s.ReadTimeout = 120000;
                    r = ReadRequest(s);
                    if (r == null) return;
                    var c = Cfg();
                    if (r.Method == "OPTIONS") { WriteHead(s, 204, "No Content", new KeyValuePair<string, string>[0], r); return; }
                    if (r.Path == "/" || r.Path == "/agentsii/health")
                    {
                        SendJson(s, r, 200, "OK", "{\"ok\":true,\"name\":\"agentsii bridge\",\"version\":" + Json.Quote(AppInfo.Version) + ",\"models\":" + c.Routes.Count + "}");
                        return;
                    }
                    if (r.Method == "GET" && r.Path.TrimEnd('/') == "/v1/models")
                    {
                        SendJson(s, r, 200, "OK", ModelsJson(c));
                        return;
                    }
                    Forward(s, r, c);
                }
                catch (Exception e)
                {
                    BLog((r != null ? r.Method + " " + r.Path + ": " : "") + "error: " + e.Message);
                    try { if (s != null) SendJson(s, r, 502, "Bad Gateway", ErrorJson("api_error", "agentsii bridge: " + e.Message)); } catch { }
                }
            }
        }

        static void Forward(Stream s, Req r, BridgeConfig c)
        {
            byte[] body = r.Body;
            string from = null, to = null;
            bool isMessages = r.Path.StartsWith("/v1/messages", StringComparison.OrdinalIgnoreCase);
            if (r.Method == "POST" && isMessages && body.Length > 0)
            {
                var text = Encoding.UTF8.GetString(body);
                var nt = RewriteBody(text, c, text.Contains("\"effort\"") ? Efforts(c, r) : null, out from, out to);
                if (!ReferenceEquals(nt, text)) body = Encoding.UTF8.GetBytes(nt);
            }

            var req = (HttpWebRequest)WebRequest.Create(c.Upstream + r.Target);
            req.Method = r.Method;
            req.Timeout = 600000;
            req.ReadWriteTimeout = 600000;
            req.AllowAutoRedirect = false;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.None;
            req.ServicePoint.Expect100Continue = false;
            foreach (var kv in r.Headers)
            {
                if (SkipReqHeaders.Contains(kv.Key) || kv.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (string.Equals(kv.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) req.ContentType = kv.Value;
                    else if (string.Equals(kv.Key, "Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = kv.Value;
                    else if (string.Equals(kv.Key, "User-Agent", StringComparison.OrdinalIgnoreCase)) req.UserAgent = kv.Value;
                    else req.Headers[kv.Key] = kv.Value;
                }
                catch { }
            }
            if (string.IsNullOrEmpty(r.H("User-Agent"))) req.UserAgent = Engine.UA;
            if (r.Method != "GET" && r.Method != "HEAD")
            {
                req.ContentLength = body.Length;
                using (var rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
            }

            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException we)
            {
                resp = we.Response as HttpWebResponse;
                if (resp == null)
                {
                    BLog(r.Method + " " + r.Path + (from != null ? " " + from + " -> " + to : "") + ": could not reach Refuseless: " + we.Message);
                    SendJson(s, r, 502, "Bad Gateway", ErrorJson("api_error", "agentsii bridge could not reach Refuseless: " + we.Message));
                    return;
                }
            }
            using (resp)
            {
                int status = (int)resp.StatusCode;
                BLog(r.Method + " " + r.Path + (from != null ? " " + from + " -> " + to : "") + " : " + status);
                // Refuseless may not have the token-counting endpoint: give a rough estimate instead of an error.
                if (r.Path.EndsWith("/count_tokens", StringComparison.OrdinalIgnoreCase) && (status == 404 || status == 405 || status == 501))
                {
                    SendJson(s, r, 200, "OK", "{\"input_tokens\":" + Math.Max(1, body.Length / 4).ToString(CultureInfo.InvariantCulture) + "}");
                    return;
                }
                var hs = new List<KeyValuePair<string, string>>();
                foreach (string k in resp.Headers.AllKeys)
                {
                    if (SkipRespHeaders.Contains(k)) continue;
                    hs.Add(new KeyValuePair<string, string>(k, resp.Headers[k]));
                }
                WriteHead(s, status, resp.StatusDescription, hs, r);
                if (r.Method == "HEAD") return;
                using (var us = resp.GetResponseStream())
                {
                    var buf = new byte[16384];
                    int n;
                    while ((n = us.Read(buf, 0, buf.Length)) > 0) { s.Write(buf, 0, n); s.Flush(); }
                }
            }
        }

        // ---------- request body: swap the model, drop fields Refuseless rejected ----------

        static readonly string[] EffortOrder = { "low", "medium", "high", "xhigh", "max" };

        // Claude Desktop offers Claude's effort levels; most Refuseless models take only low/high/max.
        // Keep a level the model has, else use the nearest one above it, else the nearest below.
        public static string FitEffort(string effort, List<string> supported)
        {
            int want = Array.IndexOf(EffortOrder, effort);
            if (want < 0) return effort;
            if (supported == null || supported.Count == 0)
            {
                if (effort == "medium") return "high";
                if (effort == "xhigh") return "max";
                return effort;
            }
            if (supported.Contains(effort)) return effort;
            for (int i = want + 1; i < EffortOrder.Length; i++) if (supported.Contains(EffortOrder[i])) return EffortOrder[i];
            for (int i = want - 1; i >= 0; i--) if (supported.Contains(EffortOrder[i])) return EffortOrder[i];
            return effort;
        }

        static string StringValue(string raw)
        {
            var cur = Json.Parse("[" + raw + "]") as object[];
            return cur != null && cur.Length == 1 ? cur[0] as string : null;
        }

        // Rewrites only the top-level members it has to; everything else is copied byte for byte.
        // efforts: the reasoning levels each Refuseless model accepts (from /v1/models), or null if unknown.
        public static string RewriteBody(string json, BridgeConfig c, Dictionary<string, List<string>> efforts, out string from, out string to)
        {
            from = null; to = null;
            var members = TopLevelMembers(json);
            if (members == null) return json;
            foreach (var m in members)
                if (m[0] == "model") { from = StringValue(m[1]); if (from != null) to = MapModel(from, c); }
            List<string> sup = null;
            if (to != null && efforts != null) efforts.TryGetValue(to, out sup);

            bool changed = false;
            var outParts = new List<string>();
            foreach (var m in members)
            {
                string key = m[0], val = m[1];
                if (key == "model" && from != null && to != from) { val = Json.Quote(to); changed = true; }
                else if (key == "thinking" && c.DropThinking) { changed = true; continue; }
                else if (key == "output_config")
                {
                    var oc = Json.Parse(val) as Dictionary<string, object>;
                    object ev;
                    if (oc != null && oc.TryGetValue("effort", out ev) && ev is string)
                    {
                        if (c.DropEffort)
                        {
                            oc.Remove("effort");
                            changed = true;
                            if (oc.Count == 0) continue;
                            val = Json.Serialize(oc);
                        }
                        else
                        {
                            var fit = FitEffort((string)ev, sup);
                            if (fit != (string)ev) { oc["effort"] = fit; val = Json.Serialize(oc); changed = true; }
                        }
                    }
                }
                outParts.Add(Json.Quote(key) + ":" + val);
            }
            if (!changed) return json;
            return "{" + string.Join(",", outParts) + "}";
        }

        // ---------- reasoning levels per model (from Refuseless /v1/models, refreshed hourly) ----------

        static readonly object EffLock = new object();
        static Dictionary<string, List<string>> effCache;
        static DateTime effTime = DateTime.MinValue;

        static Dictionary<string, List<string>> Efforts(BridgeConfig c, Req r)
        {
            lock (EffLock)
            {
                if (effCache != null && (DateTime.UtcNow - effTime).TotalMinutes < 60) return effCache;
                var res = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(c.Upstream + "/v1/models");
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    req.UserAgent = Engine.UA;
                    req.Accept = "application/json";
                    foreach (var h in new[] { "Authorization", "x-api-key" })
                        if (!string.IsNullOrEmpty(r.H(h))) req.Headers[h] = r.H(h);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var data = Json.Get(Json.Parse(sr.ReadToEnd()), "data") as object[];
                        if (data != null)
                            foreach (var m in data)
                            {
                                var id = Json.Get(m, "id") as string;
                                var ef = Json.Get(m, "reasoning_efforts") as object[];
                                if (id != null && ef != null) res[id] = ef.OfType<string>().ToList();
                            }
                    }
                }
                catch (Exception e) { BLog("could not read model reasoning levels: " + e.Message); }
                effCache = res;
                effTime = res.Count > 0 ? DateTime.UtcNow : DateTime.UtcNow.AddMinutes(-55); // retry in 5 min on failure
                return effCache;
            }
        }

        // [key, raw value text] for each member of the top-level object, or null if it isn't one.
        public static List<string[]> TopLevelMembers(string s)
        {
            int i = 0, n = s.Length;
            var res = new List<string[]>();
            SkipWs(s, ref i);
            if (i >= n || s[i] != '{') return null;
            i++;
            SkipWs(s, ref i);
            if (i < n && s[i] == '}') return res;
            while (i < n)
            {
                SkipWs(s, ref i);
                if (i >= n || s[i] != '"') return null;
                int ks = i;
                if (!SkipString(s, ref i)) return null;
                var keyObj = Json.Parse("[" + s.Substring(ks, i - ks) + "]") as object[];
                if (keyObj == null || keyObj.Length != 1) return null;
                SkipWs(s, ref i);
                if (i >= n || s[i] != ':') return null;
                i++;
                SkipWs(s, ref i);
                int vs = i;
                if (!SkipValue(s, ref i)) return null;
                res.Add(new[] { (string)keyObj[0], s.Substring(vs, i - vs) });
                SkipWs(s, ref i);
                if (i < n && s[i] == ',') { i++; continue; }
                if (i < n && s[i] == '}') return res;
                return null;
            }
            return null;
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        static bool SkipString(string s, ref int i)
        {
            i++; // opening quote
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '\\') { i += 2; continue; }
                i++;
                if (ch == '"') return true;
            }
            return false;
        }

        static bool SkipValue(string s, ref int i)
        {
            if (i >= s.Length) return false;
            char c0 = s[i];
            if (c0 == '"') return SkipString(s, ref i);
            if (c0 == '{' || c0 == '[')
            {
                int depth = 0;
                while (i < s.Length)
                {
                    char ch = s[i];
                    if (ch == '"') { if (!SkipString(s, ref i)) return false; continue; }
                    if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']') { depth--; if (depth == 0) { i++; return true; } }
                    i++;
                }
                return false;
            }
            int st = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']' && s[i] != ' ' && s[i] != '\t' && s[i] != '\r' && s[i] != '\n') i++;
            return i > st;
        }
    }
    // Puts the Refuseless setup straight into Claude Desktop, the way its own "Apply Changes" does: a saved configuration
    // in Claude-3p\configLibrary (<id>.json) marked as applied in _meta.json. No Developer mode, no import for the user.
    // Anthropic's docs: a key written unencrypted by a tool works, and the app encrypts it at its next launch.
    // The app reads the files only at start, so a running Claude Desktop is closed and opened again.
    public static class DesktopApp
    {
        public const string EntryId = "7a3c9e52-1f4b-4d8a-b6e0-2c5d8f1a9e37";
        public const string EntryName = "Refuseless (agentsii)";
        public static bool Restarted;

        static string EnvDir(string name, string fallback)
        {
            var v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) || v.Trim().Length == 0 ? fallback : v.Trim();
        }

        // Where Claude Desktop (third-party mode) keeps its data on this device.
        public static List<string> DataDirs()
        {
            var res = new List<string>();
            var over = Environment.GetEnvironmentVariable("AGENTSII_CLAUDE3P_DIR");
            if (!string.IsNullOrEmpty(over) && over.Trim().Length > 0) { res.Add(Path.GetFullPath(over.Trim())); return res; }
            if (!Engine.IsWin)
            {
                var home = Engine.ClaudeHome;
                res.Add(Environment.OSVersion.Platform == PlatformID.MacOSX || Directory.Exists("/Applications")
                    ? Path.Combine(home, "Library", "Application Support", "Claude-3p")
                    : Path.Combine(EnvDir("XDG_CONFIG_HOME", Path.Combine(home, ".config")), "Claude-3p"));
                return res;
            }
            var local = EnvDir("LOCALAPPDATA", Path.Combine(Engine.ClaudeHome, @"AppData\Local"));
            var roaming = EnvDir("APPDATA", Path.Combine(Engine.ClaudeHome, @"AppData\Roaming"));
            var la = Path.Combine(local, "Claude-3p");
            var ro = Path.Combine(roaming, "Claude-3p");
            if (Directory.Exists(la)) res.Add(la);
            else if (Directory.Exists(ro)) res.Add(ro); // an older version; the app moves this folder to %LOCALAPPDATA% itself
            try
            {
                var pk = Path.Combine(local, "Packages");
                if (Directory.Exists(pk))
                    foreach (var pkg in Directory.GetDirectories(pk, "Claude_*"))
                        foreach (var sub in new[] { @"LocalCache\Local\Claude-3p", @"LocalCache\Roaming\Claude-3p" })
                        {
                            var d = Path.Combine(pkg, sub);
                            if (Directory.Exists(d)) res.Add(d);
                        }
            }
            catch { }
            if (res.Count == 0) res.Add(la);
            return res;
        }

        static void WriteJson(string file, object o)
        {
            File.WriteAllText(file, Json.Pretty(o) + "\n", new UTF8Encoding(false));
        }

        // Writes the configuration into every Claude Desktop data folder and makes it the applied one. Returns the folders.
        public static List<string> Apply(System.Collections.Specialized.OrderedDictionary config)
        {
            var cfg = new System.Collections.Specialized.OrderedDictionary();
            foreach (System.Collections.DictionaryEntry e in config) cfg[e.Key] = e.Value;
            // Open straight into this connection instead of the Claude.ai sign-in screen. The user can change it in the app.
            cfg["deploymentMode"] = "3p";
            cfg["disableDeploymentModeChooser"] = true; // the same for versions before deploymentMode

            var running = FindRunning();
            var relaunch = running.Count > 0 ? RelaunchCommand(running) : null;
            if (running.Count > 0) Close(running);

            var done = new List<string>();
            foreach (var dir in DataDirs())
            {
                var lib = Path.Combine(dir, "configLibrary");
                Directory.CreateDirectory(lib);
                WriteJson(Path.Combine(lib, EntryId + ".json"), cfg);
                var metaFile = Path.Combine(lib, "_meta.json");
                Dictionary<string, object> meta = null;
                if (File.Exists(metaFile))
                {
                    var bak = Path.Combine(lib, "_meta.before-agentsii.json");
                    if (!File.Exists(bak)) File.Copy(metaFile, bak);
                    meta = Json.Parse(File.ReadAllText(metaFile)) as Dictionary<string, object>;
                }
                if (meta == null) meta = new Dictionary<string, object>();
                var entries = new List<object>();
                var old = Json.Get(meta, "entries") as object[];
                if (old != null) foreach (var en in old) if (!EntryId.Equals(Json.Get(en, "id") as string)) entries.Add(en);
                var mine = new System.Collections.Specialized.OrderedDictionary();
                mine["id"] = EntryId;
                mine["name"] = EntryName;
                entries.Add(mine);
                meta["appliedId"] = EntryId;
                meta["entries"] = entries;
                WriteJson(metaFile, meta);
                done.Add(dir);
            }

            Restarted = false;
            if (relaunch != null)
            {
                try { Process.Start(relaunch[0], relaunch[1]); Restarted = true; } catch { }
            }
            return done;
        }

        // "--remove-bridge": take our configuration out again. The applied slot goes back to what was applied before
        // setup, if that configuration is still there; otherwise nothing is applied and the app opens the Claude.ai sign-in.
        public static void Remove()
        {
            foreach (var dir in DataDirs())
            {
                var lib = Path.Combine(dir, "configLibrary");
                var metaFile = Path.Combine(lib, "_meta.json");
                try
                {
                    var f = Path.Combine(lib, EntryId + ".json");
                    if (File.Exists(f)) File.Delete(f);
                    if (!File.Exists(metaFile)) continue;
                    var meta = Json.Parse(File.ReadAllText(metaFile)) as Dictionary<string, object>;
                    if (meta == null) continue;
                    var entries = new List<object>();
                    var old = Json.Get(meta, "entries") as object[];
                    if (old != null) foreach (var en in old) if (!EntryId.Equals(Json.Get(en, "id") as string)) entries.Add(en);
                    meta["entries"] = entries;
                    if (EntryId.Equals(Json.Get(meta, "appliedId") as string))
                    {
                        string before = null;
                        try
                        {
                            var bak = Path.Combine(lib, "_meta.before-agentsii.json");
                            if (File.Exists(bak)) before = Json.Get(Json.Parse(File.ReadAllText(bak)), "appliedId") as string;
                        }
                        catch { }
                        if (before != null && entries.Any(en => before.Equals(Json.Get(en, "id") as string))) meta["appliedId"] = before;
                        else meta.Remove("appliedId");
                    }
                    WriteJson(metaFile, meta);
                }
                catch { }
            }
        }

        static bool HasMeta(string dir) { return File.Exists(Path.Combine(dir, "configLibrary", "_meta.json")); }
        static bool HasEntry(string dir) { return File.Exists(Path.Combine(dir, "configLibrary", EntryId + ".json")); }

        // Setup has put our configuration on this device (applied or not).
        public static bool Installed() { return DataDirs().Any(d => HasEntry(d)); }

        // Claude Desktop opens with our configuration.
        public static bool Applied()
        {
            foreach (var dir in DataDirs())
            {
                if (!HasMeta(dir)) continue;
                try
                {
                    var meta = Json.Parse(File.ReadAllText(Path.Combine(dir, "configLibrary", "_meta.json")));
                    if (EntryId.Equals(Json.Get(meta, "appliedId") as string)) return true;
                }
                catch { }
            }
            return false;
        }

        // Switch Claude Desktop between the user's Claude.ai account and our Refuseless configuration, and restart it if
        // it is open. Account: nothing is applied, so the app opens the Claude.ai sign-in (our entry is also set to
        // deploymentMode 1p, which the app documents as "always Claude.ai sign-in"). Refuseless: our entry is applied
        // again with deploymentMode 3p. Our entry and the bridge stay, so switching back needs no key. Returns the folders.
        public static List<string> Switch(bool refuseless)
        {
            var dirs = DataDirs().Where(d => refuseless ? HasEntry(d) : (HasMeta(d) || HasEntry(d))).ToList();
            Restarted = false;
            if (dirs.Count == 0) return dirs;

            var running = FindRunning();
            var relaunch = running.Count > 0 ? RelaunchCommand(running) : null;
            if (running.Count > 0) Close(running);

            var done = new List<string>();
            foreach (var dir in dirs)
            {
                var lib = Path.Combine(dir, "configLibrary");
                try
                {
                    var entryFile = Path.Combine(lib, EntryId + ".json");
                    if (File.Exists(entryFile))
                    {
                        // Change only these two keys: the app has encrypted the key in this file and it must stay as it is.
                        var entry = Json.Parse(File.ReadAllText(entryFile)) as Dictionary<string, object>;
                        if (entry != null)
                        {
                            entry["deploymentMode"] = refuseless ? "3p" : "1p";
                            entry["disableDeploymentModeChooser"] = refuseless;
                            WriteJson(entryFile, entry);
                        }
                    }
                    var metaFile = Path.Combine(lib, "_meta.json");
                    Dictionary<string, object> meta = null;
                    if (File.Exists(metaFile)) meta = Json.Parse(File.ReadAllText(metaFile)) as Dictionary<string, object>;
                    if (meta == null) meta = new Dictionary<string, object>();
                    if (refuseless)
                    {
                        var entries = new List<object>();
                        var old = Json.Get(meta, "entries") as object[];
                        if (old != null) foreach (var en in old) if (!EntryId.Equals(Json.Get(en, "id") as string)) entries.Add(en);
                        var mine = new System.Collections.Specialized.OrderedDictionary();
                        mine["id"] = EntryId;
                        mine["name"] = EntryName;
                        entries.Add(mine);
                        meta["entries"] = entries;
                        meta["appliedId"] = EntryId;
                    }
                    else meta.Remove("appliedId");
                    WriteJson(metaFile, meta);
                    done.Add(dir);
                }
                catch { }
            }

            if (relaunch != null)
            {
                try { Process.Start(relaunch[0], relaunch[1]); Restarted = true; } catch { }
            }
            return done;
        }

        // ---------- the running app ----------

        static string ProcPath(Process p)
        {
            try { return p.MainModule.FileName; } catch { return null; }
        }

        // Claude Desktop only (Store/MSIX or the per-user install), never the Claude Code CLI, which is also claude.exe.
        static List<Process> FindRunning()
        {
            var res = new List<Process>();
            if (!Engine.IsWin) return res;
            foreach (var p in Process.GetProcessesByName("Claude"))
            {
                var path = ProcPath(p);
                if (path == null) continue;
                if (path.IndexOf(@"\WindowsApps\Claude_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf(@"\AnthropicClaude\", StringComparison.OrdinalIgnoreCase) >= 0) res.Add(p);
            }
            return res;
        }

        // How to open it again: the Store/MSIX app through its app ID, the per-user install through its launcher.
        static string[] RelaunchCommand(List<Process> procs)
        {
            foreach (var p in procs)
            {
                var path = ProcPath(p);
                if (path == null) continue;
                var m = Regex.Match(path, @"^(.*\\WindowsApps\\(Claude)_[^\\]*__([a-z0-9]+))\\", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string appId = "Claude";
                    try
                    {
                        var man = File.ReadAllText(Path.Combine(m.Groups[1].Value, "AppxManifest.xml"));
                        var am = Regex.Match(man, @"<Application\s[^>]*\bId=""([^""]+)""");
                        if (am.Success) appId = am.Groups[1].Value;
                    }
                    catch { }
                    return new[] { "explorer.exe", "shell:AppsFolder\\" + m.Groups[2].Value + "_" + m.Groups[3].Value + "!" + appId };
                }
                var i = path.IndexOf(@"\AnthropicClaude\", StringComparison.OrdinalIgnoreCase);
                if (i >= 0)
                {
                    var stub = Path.Combine(path.Substring(0, i), @"AnthropicClaude\claude.exe");
                    return new[] { File.Exists(stub) ? stub : path, "" };
                }
            }
            return null;
        }

        static void Close(List<Process> procs)
        {
            foreach (var p in procs) { try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { } }
            var until = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < until && procs.Any(p => { try { return !p.HasExited; } catch { return false; } })) Thread.Sleep(300);
            // It keeps running in the tray after its window closes: end it so it reads the new configuration at start.
            foreach (var p in FindRunning()) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
            Thread.Sleep(500);
        }
    }
}
