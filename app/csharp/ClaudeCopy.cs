// agentsii -- "Claude (agentsii)": a second, separate copy of the Claude desktop app that runs on the agentsii models.
// The user's own Claude app is left as it is, signed in to their account. The copy lives in
// %LOCALAPPDATA%\agentsii\claude-app and keeps all its data in %LOCALAPPDATA%\agentsii\claude-data.
//
// How the two stay apart (from Claude Desktop's own code): on Windows the app keeps its third-party configuration and
// data in "<LOCALAPPDATA>\Claude-3p", where <LOCALAPPDATA> is the environment variable. The launcher
// ("agentsii-bridge.exe --open-claude", behind the Claude (agentsii) shortcuts) starts the copy with LOCALAPPDATA set to
// the copy's own data folder and with its own --user-data-dir. So the copy only sees its own configuration and the
// user's Claude app never sees it. The copy's configuration also turns off claude:// link registration (the user's app
// keeps its sign-in links) and auto-updates (running setup again updates the copy).
// The files come from the user's own Claude app when it is installed, otherwise from Anthropic's download, and
// claude.exe must carry Anthropic's valid signature. C# 5, .NET Framework 4.8.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Agentsii
{
    public static class ClaudeCopy
    {
        public const string AppName = "Claude (agentsii)";
        public const string AppUserModelId = "agentsii.Claude";
        public const string DownloadUrl = "https://claude.ai/api/desktop/win32/x64/msix/latest/redirect";
        // Used only when the address above does not answer (the version it served when this was written).
        const string FallbackUrl = "https://downloads.claude.ai/releases/win32/x64/19.9903.1/Claude-f254c3e77c997354f53c20415f7be138de1bcb8e.msix";
        const string StorePublisherId = "pzs8sxrjxfjjc";
        // Settings this copy depends on. A Claude app without them is too old to copy (it is downloaded instead).
        static readonly string[] Markers = { "Claude-3p", "disableDeepLinkRegistration" };

        public static string AppDir { get { return Path.Combine(Bridge.Dir, "claude-app"); } }
        public static string DataDir { get { return Path.Combine(Bridge.Dir, "claude-data"); } }
        public static string LocalDir { get { return Path.Combine(DataDir, "Local"); } }
        public static string UserDataDir { get { return Path.Combine(Path.Combine(DataDir, "Roaming"), "Claude"); } }
        public static string ThirdPartyDir { get { return Path.Combine(LocalDir, "Claude-3p"); } }
        public static string ExePath { get { return Path.Combine(AppDir, "claude.exe"); } }
        static string SourceFile { get { return Path.Combine(AppDir, "agentsii-source.json"); } }
        static string RunBackupFile { get { return Path.Combine(Bridge.Dir, "claude-run-value.txt"); } }
        public static string StartMenuShortcut { get { return Shortcut(Environment.SpecialFolder.Programs); } }
        public static string DesktopShortcut { get { return Shortcut(Environment.SpecialFolder.DesktopDirectory); } }

        // The shell's folder even when it does not exist yet (GetFolderPath returns "" then); null if there is none.
        static string Shortcut(Environment.SpecialFolder folder) { return Shortcut(folder, AppName); }

        static string Shortcut(Environment.SpecialFolder folder, string name)
        {
            var dir = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".lnk");
        }

        // The app's name in older versions of this setup: those shortcuts are deleted when the current ones are made.
        static readonly string[] OlderAppNames = { "Claude (Refuseless)" };

        static void DeleteOlderShortcuts()
        {
            foreach (var name in OlderAppNames)
                foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
                {
                    var lnk = Shortcut(folder, name);
                    try { if (lnk != null && File.Exists(lnk)) File.Delete(lnk); } catch { }
                }
        }

        public static bool Installed { get { return File.Exists(ExePath); } }
        public static bool WasRunning; // setup closed it to update it: open it again at the end

        static void Say(string detail) { Engine.Progress("desktop", "running", detail); }

        // ---------- versions ----------

        // "19.9903.1", "19.9903.1.0" and "app-19.9903.1" all compare as 19.9903.1.0.
        public static Version ParseVersion(string v)
        {
            var m = Regex.Match(v ?? "", @"\d+(\.\d+){0,3}");
            var parts = new List<int>();
            if (m.Success)
                foreach (var p in m.Value.Split('.')) { int n; parts.Add(int.TryParse(p, out n) ? n : 0); }
            while (parts.Count < 4) parts.Add(0);
            return new Version(parts[0], parts[1], parts[2], parts[3]);
        }

        // The version Anthropic's download address serves now, or null if it does not answer.
        public static string LatestOnlineVersion()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(DownloadUrl);
                req.UserAgent = Engine.UA;
                req.Timeout = 15000;
                req.AllowAutoRedirect = false;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    var m = Regex.Match(resp.Headers["Location"] ?? "", @"/releases/win32/x64/([\d.]+)/");
                    return m.Success ? m.Groups[1].Value : null;
                }
            }
            catch { return null; }
        }

        public static string CopyVersion()
        {
            try { return Json.Get(Json.Parse(File.ReadAllText(SourceFile)), "version") as string; }
            catch { return null; }
        }

        // ---------- where a copy can come from ----------

        public class Source { public string Dir; public string Kind; public string Version; }

        public static bool LooksLikeApp(string dir)
        {
            try
            {
                return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "claude.exe")) &&
                    File.Exists(Path.Combine(Path.Combine(dir, "resources"), "app.asar"));
            }
            catch { return false; }
        }

        // True when the app's code (resources\app.asar, stored uncompressed) mentions every marker.
        public static bool SupportsCopy(string dir)
        {
            try
            {
                var asar = Path.Combine(Path.Combine(dir, "resources"), "app.asar");
                var left = new List<byte[]>(Markers.Select(s => Encoding.ASCII.GetBytes(s)));
                int longest = left.Max(b => b.Length);
                var buf = new byte[4 << 20];
                int keep = 0;
                using (var f = new FileStream(asar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                {
                    while (left.Count > 0)
                    {
                        int n = f.Read(buf, keep, buf.Length - keep);
                        if (n <= 0) break;
                        int len = keep + n;
                        left.RemoveAll(p => IndexOf(buf, len, p) >= 0);
                        keep = Math.Min(longest - 1, len);
                        Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
                    }
                }
                return left.Count == 0;
            }
            catch { return false; }
        }

        static int IndexOf(byte[] buf, int len, byte[] pat)
        {
            int i = 0;
            while (true)
            {
                i = Array.IndexOf(buf, pat[0], i, len - i);
                if (i < 0 || i > len - pat.Length) return -1;
                int j = 1;
                while (j < pat.Length && buf[i + j] == pat[j]) j++;
                if (j == pat.Length) return i;
                i++;
            }
        }

        // The user's own Claude app: the Store/MSIX package and the older per-user install. Newest first.
        public static List<Source> InstalledSources()
        {
            var res = new List<Source>();
            var over = Environment.GetEnvironmentVariable("AGENTSII_CLAUDE_SOURCE"); // tests
            if (over != null)
            {
                if (LooksLikeApp(over)) res.Add(new Source { Dir = Path.GetFullPath(over), Kind = "test", Version = "0.0.1" });
                return res;
            }
            if (!Engine.IsWin) return res;
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    if (k != null)
                        foreach (var name in k.GetSubKeyNames())
                        {
                            // Claude_<version>_x64__pzs8sxrjxfjjc
                            var parts = name.Split('_');
                            if (parts.Length < 5 || parts[0] != "Claude" || !parts[2].Equals("x64", StringComparison.OrdinalIgnoreCase) ||
                                !parts[parts.Length - 1].Equals(StorePublisherId, StringComparison.OrdinalIgnoreCase)) continue;
                            string root = null;
                            using (var pk = k.OpenSubKey(name)) root = pk == null ? null : pk.GetValue("PackageRootFolder") as string;
                            if (string.IsNullOrEmpty(root))
                                root = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"), name);
                            var dir = Path.Combine(root, "app");
                            if (LooksLikeApp(dir)) res.Add(new Source { Dir = dir, Kind = "Store app", Version = parts[1] });
                        }
                }
            }
            catch { }
            try
            {
                var la = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                var ac = string.IsNullOrEmpty(la) ? null : Path.Combine(la, "AnthropicClaude");
                if (ac != null && Directory.Exists(ac))
                    foreach (var d in Directory.GetDirectories(ac, "app-*"))
                        if (LooksLikeApp(d)) res.Add(new Source { Dir = d, Kind = "installed app", Version = Path.GetFileName(d).Substring(4) });
            }
            catch { }
            // A running Claude app shows where it is installed, too.
            foreach (var exe in DesktopApp.RunningPaths())
            {
                var dir = Path.GetDirectoryName(exe);
                if (!LooksLikeApp(dir) || res.Any(s => string.Equals(s.Dir.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) continue;
                var m = Regex.Match(dir, @"Claude_([\d.]+)_|app-([\d.]+)", RegexOptions.IgnoreCase);
                res.Add(new Source { Dir = dir, Kind = "running app", Version = m.Success ? (m.Groups[1].Value + m.Groups[2].Value) : "0" });
            }
            return res.OrderByDescending(s => ParseVersion(s.Version)).ToList();
        }

        // ---------- getting the files ----------

        public class PrepareResult
        {
            public bool Ok;
            public string Version, From, Error;
            public string Label { get { return From == "copy" ? "Copied" : From == "download" ? "Downloaded" : From == "kept" ? "Up to date" : ""; } }
        }

        // Puts the app's files in place: copied from the user's own Claude app when it is installed, otherwise downloaded
        // from Anthropic. A copy already in place is kept unless a newer Claude is available.
        public static PrepareResult Prepare()
        {
            var r = new PrepareResult();
            WasRunning = false;
            try
            {
                bool test = Environment.GetEnvironmentVariable("AGENTSII_CLAUDE_SOURCE") != null || Environment.GetEnvironmentVariable("AGENTSII_CLAUDE_MSIX") != null;
                if (!Engine.IsWin && !test) throw new Exception("it is made on Windows only");
                Directory.CreateDirectory(Bridge.Dir);
                var sources = new List<Source>();
                foreach (var s in InstalledSources())
                {
                    if (SupportsCopy(s.Dir)) sources.Add(s);
                    else Engine.Log("info", "Your Claude app in " + s.Dir + " (version " + s.Version + ") is too old to copy.");
                }
                var have = Installed ? CopyVersion() : null;
                string why;
                if (have != null && Verify(ExePath, out why))
                {
                    string newer = null;
                    if (sources.Count > 0) { if (ParseVersion(sources[0].Version) > ParseVersion(have)) newer = sources[0].Version; }
                    else
                    {
                        var online = LatestOnlineVersion();
                        if (online != null && ParseVersion(online) > ParseVersion(have)) newer = online;
                    }
                    if (newer == null)
                    {
                        r.Ok = true; r.Version = have; r.From = "kept";
                        Engine.Log("ok", AppName + " is already in place (Claude " + have + ").");
                        return r;
                    }
                    Engine.Log("info", "Claude " + newer + " is available: updating " + AppName + " (now " + have + ")...");
                }

                if (IsRunning())
                {
                    Engine.Log("info", "Closing " + AppName + " to update it...");
                    WasRunning = true;
                    Close();
                }

                var staging = AppDir + ".new";
                foreach (var s in sources)
                {
                    try
                    {
                        Engine.Log("info", "Making a copy of your Claude app (" + s.Kind + ", version " + s.Version + "). Your own Claude app is not changed.");
                        DeleteDir(staging);
                        EnsureSpace(DirSize(s.Dir) + (64L << 20));
                        CopyDir(s.Dir, staging);
                        Say("Checking the signature");
                        if (!Verify(Path.Combine(staging, "claude.exe"), out why)) throw new Exception(why);
                        Commit(staging, s.Version, s.Kind + ": " + s.Dir);
                        r.Ok = true; r.Version = s.Version; r.From = "copy";
                        Engine.Log("ok", "Copied your Claude app (version " + s.Version + ") to " + AppDir);
                        return r;
                    }
                    catch (Exception e)
                    {
                        Engine.Log("warn", "Could not copy " + s.Dir + ": " + e.Message);
                        try { DeleteDir(staging); } catch { }
                    }
                }

                Engine.Log("info", sources.Count == 0
                    ? "Claude is not installed on this computer: downloading it from Anthropic (about 330 MB)..."
                    : "Downloading Claude from Anthropic (about 330 MB)...");
                string pkg = null, version;
                bool ours = false;
                try
                {
                    var local = Environment.GetEnvironmentVariable("AGENTSII_CLAUDE_MSIX"); // tests: a package already on disk
                    if (!string.IsNullOrEmpty(local) && File.Exists(local)) pkg = local;
                    else
                    {
                        EnsureSpace(1300L << 20);
                        pkg = Path.Combine(Bridge.Dir, "claude-download.msix");
                        ours = true;
                        Download(pkg);
                    }
                    DeleteDir(staging);
                    version = ExtractApp(pkg, staging);
                    Say("Checking the signature");
                    if (!Verify(Path.Combine(staging, "claude.exe"), out why)) throw new Exception(why);
                    if (!SupportsCopy(staging)) Engine.Log("warn", "This Claude version may not support every setting of " + AppName + ".");
                    Commit(staging, version, "download");
                }
                catch
                {
                    try { DeleteDir(staging); } catch { }
                    if (have != null && Verify(ExePath, out why))
                    {
                        Engine.Log("warn", "Could not get a newer Claude: keeping " + AppName + " " + have + ".");
                        r.Ok = true; r.Version = have; r.From = "kept";
                        return r;
                    }
                    throw;
                }
                finally
                {
                    if (ours) { try { File.Delete(pkg); } catch { } }
                }
                r.Ok = true; r.Version = version; r.From = "download";
                Engine.Log("ok", "Downloaded Claude " + version + " from Anthropic and checked Anthropic's signature.");
            }
            catch (Exception e)
            {
                r.Error = AppName + " could not be made: " + e.Message;
                Engine.Log("warn", r.Error);
            }
            return r;
        }

        static void Commit(string staging, string version, string from)
        {
            DeleteDir(AppDir);
            Directory.Move(staging, AppDir);
            var o = new OrderedDictionary();
            o["version"] = version;
            o["from"] = from;
            o["at"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            File.WriteAllText(SourceFile, Json.Pretty(o) + "\n", new UTF8Encoding(false));
        }

        static void EnsureSpace(long need)
        {
            long free = -1;
            try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Bridge.Dir))).AvailableFreeSpace; } catch { }
            if (free >= 0 && free < need)
                throw new Exception("not enough free disk space (needs " + MB(need) + " MB, " + MB(free) + " MB free)");
        }

        static long DirSize(string dir)
        {
            long total = 0;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) total += new FileInfo(f).Length;
            return total;
        }

        public static void DeleteDir(string dir)
        {
            for (int i = 0; i < 10; i++)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
                catch { Thread.Sleep(500); }
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        static void CopyDir(string from, string to)
        {
            from = Path.GetFullPath(from).TrimEnd('\\', '/');
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
            long total = 0, done = 0;
            foreach (var f in files) total += new FileInfo(f).Length;
            var last = DateTime.MinValue;
            Directory.CreateDirectory(to);
            foreach (var f in files)
            {
                var dst = Path.Combine(to, f.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst, true);
                done += new FileInfo(f).Length;
                if ((DateTime.UtcNow - last).TotalMilliseconds > 400)
                {
                    last = DateTime.UtcNow;
                    Say("Copying " + (total > 0 ? done * 100 / total : 0) + "%");
                }
            }
        }

        static string MB(long b) { return (b / (1024 * 1024)).ToString(); }

        static void Download(string file)
        {
            Exception last = null;
            foreach (var url in new[] { DownloadUrl, FallbackUrl })
            {
                try { DownloadOne(url, file); return; }
                catch (Exception e)
                {
                    last = e;
                    Engine.Log("warn", "Download from " + new Uri(url).Host + " failed: " + e.Message);
                    try { File.Delete(file); } catch { }
                }
            }
            throw new Exception("Claude could not be downloaded (" + (last == null ? "" : last.Message) + ")");
        }

        static bool AnthropicHost(Uri u)
        {
            var h = u.Host.ToLowerInvariant();
            return u.Scheme == "https" && (h == "claude.ai" || h.EndsWith(".claude.ai") || h == "anthropic.com" || h.EndsWith(".anthropic.com"));
        }

        static void DownloadOne(string url, string file)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = Engine.UA;
            req.Timeout = 60000;
            req.ReadWriteTimeout = 120000;
            req.AllowAutoRedirect = true;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                var final = resp.ResponseUri;
                if (!AnthropicHost(final)) throw new Exception("unexpected download address: " + final.Host);
                long total = resp.ContentLength, done = 0;
                var lastSay = DateTime.MinValue;
                using (var s = resp.GetResponseStream())
                using (var f = File.Create(file))
                {
                    var buf = new byte[1 << 20];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        f.Write(buf, 0, n);
                        done += n;
                        if ((DateTime.UtcNow - lastSay).TotalMilliseconds > 400)
                        {
                            lastSay = DateTime.UtcNow;
                            Say("Downloading " + MB(done) + (total > 0 ? " / " + MB(total) : "") + " MB");
                        }
                    }
                }
                if (total > 0 && done != total) throw new Exception("the download stopped early (" + MB(done) + " of " + MB(total) + " MB)");
                Engine.Log("info", "Downloaded " + MB(done) + " MB from " + final.Host + final.AbsolutePath);
            }
        }

        // Unpacks the app folder of Anthropic's MSIX package (a zip file) without installing the package. Returns its version.
        public static string ExtractApp(string package, string dest)
        {
            using (var z = ZipFile.OpenRead(package))
            {
                var man = z.GetEntry("AppxManifest.xml");
                if (man == null) throw new Exception("the download is not a Claude package");
                string xml;
                using (var sr = new StreamReader(man.Open(), Encoding.UTF8)) xml = sr.ReadToEnd();
                var id = Regex.Match(xml, @"<Identity\s[^>]*>", RegexOptions.Singleline).Value;
                if (!Regex.IsMatch(id, @"\sName=""Claude""") || !Regex.IsMatch(id, @"\sPublisher=""[^""]*Anthropic"))
                    throw new Exception("the download is not Anthropic's Claude package");
                var vm = Regex.Match(id, @"\sVersion=""([\d.]+)""");
                var version = vm.Success ? vm.Groups[1].Value : "0";
                var root = Path.GetFullPath(dest).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                var entries = z.Entries.Where(e => e.FullName.StartsWith("app/", StringComparison.Ordinal) && !e.FullName.EndsWith("/")).ToList();
                if (!entries.Any(e => e.FullName == "app/claude.exe")) throw new Exception("the package has no claude.exe");
                long total = entries.Sum(e => e.Length), done = 0;
                var last = DateTime.MinValue;
                foreach (var e in entries)
                {
                    // Package part names are percent-encoded ("%40ant" is "@ant").
                    var rel = Uri.UnescapeDataString(e.FullName.Substring(4)).Replace('/', Path.DirectorySeparatorChar);
                    var outPath = Path.GetFullPath(Path.Combine(dest, rel));
                    if (!outPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                    e.ExtractToFile(outPath, true);
                    done += e.Length;
                    if ((DateTime.UtcNow - last).TotalMilliseconds > 400)
                    {
                        last = DateTime.UtcNow;
                        Say("Unpacking " + (total > 0 ? done * 100 / total : 0) + "%");
                    }
                }
                return version;
            }
        }

        // ---------- Anthropic's signature on claude.exe ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WinTrustFileInfo
        {
            public int cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WinTrustData
        {
            public int cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public int dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public int dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public int dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

        public static bool Verify(string exe, out string why)
        {
            why = null;
            if (!File.Exists(exe)) { why = "claude.exe is missing"; return false; }
            if (!Engine.IsWin) return true;
            var fi = new WinTrustFileInfo { cbStruct = Marshal.SizeOf(typeof(WinTrustFileInfo)), pcwszFilePath = exe };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustFileInfo)));
            Marshal.StructureToPtr(fi, pFile, false);
            try
            {
                var data = new WinTrustData
                {
                    cbStruct = Marshal.SizeOf(typeof(WinTrustData)),
                    dwUIChoice = 2,            // WTD_UI_NONE
                    fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                    dwUnionChoice = 1,         // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwProvFlags = 0x1000       // WTD_CACHE_ONLY_URL_RETRIEVAL: no network
                };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                int rc = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                if (rc != 0) { why = "claude.exe does not carry a valid signature (0x" + rc.ToString("X8") + ")"; return false; }
            }
            finally { Marshal.DestroyStructure(pFile, typeof(WinTrustFileInfo)); Marshal.FreeHGlobal(pFile); }
            try
            {
                var subject = X509Certificate.CreateFromSignedFile(exe).Subject;
                if (subject.IndexOf("Anthropic", StringComparison.OrdinalIgnoreCase) < 0) { why = "claude.exe is not signed by Anthropic (" + subject + ")"; return false; }
            }
            catch (Exception e) { why = "could not read who signed claude.exe: " + e.Message; return false; }
            return true;
        }

        // ---------- configuration ----------

        // The copy's own configuration: the agentsii models through the bridge, opened straight into it, and nothing that would
        // reach the user's own Claude app (claude:// links, updates).
        public static void WriteConfig(OrderedDictionary config)
        {
            var cfg = new OrderedDictionary();
            foreach (DictionaryEntry e in config) cfg[e.Key] = e.Value;
            cfg["deploymentMode"] = "3p";
            cfg["disableDeploymentModeChooser"] = true;
            cfg["disableDeepLinkRegistration"] = true;
            cfg["disableAutoUpdates"] = true;
            Directory.CreateDirectory(UserDataDir);
            DesktopApp.WriteLibrary(ThirdPartyDir, cfg);
        }

        // ---------- the copy's processes ----------

        // The copy's processes, and the Claude Code it may run from its data folder (also claude.exe).
        public static List<Process> RunningCopies()
        {
            var res = new List<Process>();
            if (!Engine.IsWin) return res;
            var roots = new[] { AppDir, DataDir }.Select(d => Path.GetFullPath(d).TrimEnd('\\') + "\\").ToArray();
            foreach (var p in Process.GetProcessesByName("claude"))
            {
                try
                {
                    var path = p.MainModule.FileName;
                    if (roots.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) res.Add(p);
                }
                catch { }
            }
            return res;
        }

        public static bool IsRunning() { return RunningCopies().Count > 0; }

        public static void Close()
        {
            var r = RunningCopies();
            if (r.Count > 0) DesktopApp.CloseProcesses(r, RunningCopies);
        }

        // ---------- launcher ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
            IntPtr env, string cwd, ref StartupInfo si, out ProcessInformation pi);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        static void Message(string text)
        {
            try { MessageBoxW(IntPtr.Zero, text, AppName, 0x40); } catch { Console.WriteLine(text); }
        }

        public static string LaunchArgs() { return "--user-data-dir=\"" + UserDataDir + "\""; }

        // "--open-claude": what the Claude (agentsii) shortcuts run.
        public static int Open()
        {
            if (!Installed)
            {
                Message(AppName + " is not set up on this computer. Run agentsii-Claude-Setup.exe again.");
                return 1;
            }
            try { Bridge.EnsureRunning(); } catch { }
            try { GuardRunKey(); } catch { }
            if (Start()) return 0;
            Message(AppName + " could not be started. Run agentsii-Claude-Setup.exe again.");
            return 1;
        }

        public static bool Start()
        {
            // Both folders must exist before every start: if its data folder is missing, the app would move the user's
            // own older Claude data (%APPDATA%\Claude-3p) into it.
            Directory.CreateDirectory(ThirdPartyDir);
            Directory.CreateDirectory(UserDataDir);
            var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry e in Environment.GetEnvironmentVariables()) env[(string)e.Key] = (string)e.Value;
            env["LOCALAPPDATA"] = LocalDir;
            if (Engine.IsWin)
            {
                // Our AppUserModelID on the window (STARTF_TITLEISAPPID): the taskbar shows the copy as its own app, apart
                // from the user's Claude, and pinning it pins our shortcut, which goes through this launcher.
                var block = new StringBuilder();
                foreach (var kv in env) block.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
                block.Append('\0');
                var pEnv = Marshal.StringToHGlobalUni(block.ToString());
                try
                {
                    var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)), lpTitle = AppUserModelId, dwFlags = 0x1000 };
                    ProcessInformation pi;
                    var cmd = new StringBuilder("\"" + ExePath + "\" " + LaunchArgs());
                    if (CreateProcessW(ExePath, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x400 /* CREATE_UNICODE_ENVIRONMENT */, pEnv, AppDir, ref si, out pi))
                    {
                        CloseHandle(pi.hThread);
                        CloseHandle(pi.hProcess);
                        return true;
                    }
                }
                catch { }
                finally { Marshal.FreeHGlobal(pEnv); }
            }
            try
            {
                var psi = new ProcessStartInfo(ExePath, LaunchArgs());
                psi.UseShellExecute = false;
                psi.WorkingDirectory = AppDir;
                psi.EnvironmentVariables["LOCALAPPDATA"] = LocalDir;
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        // ---------- start at sign-in: keep the user's own entry ----------

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // Claude's "start at sign-in" entry is named "Claude". If it is turned on inside the copy, the copy would take the
        // place of the user's own entry (and point at a file that does not exist). This keeps a note of the user's entry
        // and puts it back, or removes the copy's. Runs at setup and at each start of the copy and of the bridge.
        public static void GuardRunKey()
        {
            if (!Engine.IsWin) return;
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                var v = k.GetValue("Claude") as string;
                if (v == null) { if (File.Exists(RunBackupFile)) File.Delete(RunBackupFile); return; }
                if (v.IndexOf(Path.GetFullPath(Bridge.Dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Directory.CreateDirectory(Bridge.Dir);
                    File.WriteAllText(RunBackupFile, v, new UTF8Encoding(false));
                    return;
                }
                var saved = File.Exists(RunBackupFile) ? File.ReadAllText(RunBackupFile).Trim() : "";
                if (saved.Length > 0) k.SetValue("Claude", saved); else k.DeleteValue("Claude", false);
            }
        }

        // ---------- shortcuts ----------

        public static List<string> MakeShortcuts()
        {
            var made = new List<string>();
            if (!Engine.IsWin) return made;
            if (!File.Exists(Bridge.ExePath)) { Engine.Log("warn", "No shortcuts: " + Bridge.ExePath + " is missing."); return made; }
            DeleteOlderShortcuts();
            foreach (var lnk in new[] { StartMenuShortcut, DesktopShortcut })
            {
                if (lnk == null) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                    ShellLink.Save(lnk, Bridge.ExePath, "--open-claude", Bridge.Dir, ExePath, "Claude on your agentsii models", AppUserModelId);
                    made.Add(lnk);
                }
                catch (Exception e) { Engine.Log("warn", "Could not create the shortcut " + lnk + ": " + e.Message); }
            }
            return made;
        }

        // ---------- removal ("--remove-bridge"); the folders go with %LOCALAPPDATA%\agentsii ----------

        public static void Remove()
        {
            try { Close(); } catch { }
            try { GuardRunKey(); } catch { }
            foreach (var lnk in new[] { StartMenuShortcut, DesktopShortcut }) { try { if (File.Exists(lnk)) File.Delete(lnk); } catch { } }
            if (Engine.IsWin) DeleteOlderShortcuts();
        }
    }

    // A .lnk with an AppUserModelID, through the shell's own COM objects.
    static class ShellLink
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct PropertyKey { public Guid fmtid; public int pid; }

        // PROPVARIANT holding a string (VT_LPWSTR); 24 bytes on x64.
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PropVariant { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr pwszVal; }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        interface IPropertyStore
        {
            void GetCount(out int cProps);
            void GetAt(int iProp, out PropertyKey pkey);
            void GetValue(ref PropertyKey key, IntPtr pv);
            void SetValue(ref PropertyKey key, ref PropVariant pv);
            void Commit();
        }

        public static void Save(string lnk, string target, string args, string workDir, string icon, string description, string appUserModelId)
        {
            var link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(target);
                link.SetArguments(args);
                link.SetWorkingDirectory(workDir);
                link.SetIconLocation(icon, 0);
                link.SetDescription(description);
                var store = (IPropertyStore)link;
                var key = new PropertyKey { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 }; // PKEY_AppUserModel_ID
                var pv = new PropVariant { vt = 31, pwszVal = Marshal.StringToCoTaskMemUni(appUserModelId) };  // VT_LPWSTR
                try { store.SetValue(ref key, ref pv); store.Commit(); }
                finally { Marshal.FreeCoTaskMem(pv.pwszVal); }
                ((IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }
    }
}
