// agentsii Codex Setup 2.2.0 -- entry point (GUI, or headless "--worker" mode used by the GUI and by tests)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using Path = System.IO.Path;
using System.Windows.Shapes;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

using System.Windows.Threading;

namespace Agentsii
{
    public static class Program
    {
        static string ArgValue(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (args[i] == name && i + 1 < args.Length) return args[i + 1];
            return null;
        }

        static readonly object EventLock = new object();

        public static void AddEvent(string file, Dictionary<string, object> obj)
        {
            if (string.IsNullOrEmpty(file)) return;
            string line = Json.Serialize(obj);
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    lock (EventLock) File.AppendAllText(file, line + "\n", new UTF8Encoding(false));
                    return;
                }
                catch { Thread.Sleep(50); }
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Engine.Init();
            string mode = ArgValue(args, "--worker");
            if (mode == null) mode = Environment.GetEnvironmentVariable("AGENTSII_WORKER");
            if (!string.IsNullOrEmpty(mode))
            {
                string events = ArgValue(args, "--events") ?? Environment.GetEnvironmentVariable("AGENTSII_EVENTS");
                string modelsFile = ArgValue(args, "--models") ?? Environment.GetEnvironmentVariable("AGENTSII_MODELS_FILE");
                string key = Environment.GetEnvironmentVariable("MOHA_SETUP_KEY");
                foreach (var v in new[] { "AGENTSII_WORKER", "AGENTSII_EVENTS", "AGENTSII_MODELS_FILE", "MOHA_SETUP_KEY" })
                    Environment.SetEnvironmentVariable(v, null);
                return RunWorker(mode, events, modelsFile, key);
            }
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var gui = new Gui();
            app.Run(gui.Window);
            return 0;
        }

        public static Dictionary<string, List<string>> EffortMap(object o)
        {
            var r = new Dictionary<string, List<string>>();
            var d = o as IDictionary<string, object>;
            if (d == null) return r;
            foreach (var kv in d)
            {
                var en = kv.Value as System.Collections.IEnumerable;
                if (en == null || kv.Value is string) continue;
                var l = new List<string>();
                foreach (var x in en) if (x != null) l.Add(x.ToString());
                if (l.Count > 0) r[kv.Key] = l;
            }
            return r;
        }

        static int RunWorker(string mode, string events, string modelsFile, string key)
        {
            Engine.LogCb = (l, m) => AddEvent(events, new Dictionary<string, object> { { "t", "log" }, { "level", l }, { "msg", m } });
            Engine.ProgressCb = (id, st, d) => AddEvent(events, new Dictionary<string, object> { { "t", "step" }, { "id", id }, { "state", st }, { "detail", d } });
            try
            {
                if (mode == "fetch")
                {
                    var r = Engine.GetModels(key);
                    AddEvent(events, new Dictionary<string, object> {
                        { "t", "result" }, { "kind", "fetch" }, { "ok", r.Ok }, { "keyError", r.KeyError }, { "fetched", r.Fetched },
                        { "models", r.Models }, { "ctx", r.Ctx }, { "efforts", r.Efforts }, { "notes", r.Notes }, { "message", Engine.ProtectText(r.Message) } });
                    return 0;
                }
                if (mode == "setup")
                {
                    string model = Environment.GetEnvironmentVariable("AGENTSII_MODEL");
                    var models = new List<string>();
                    var ctx = new Dictionary<string, double>();
                    var efforts = new Dictionary<string, List<string>>();
                    if (!string.IsNullOrEmpty(modelsFile) && File.Exists(modelsFile))
                    {
                        var mj = Json.Parse(File.ReadAllText(modelsFile));
                        var ml = Json.Get(mj, "models") as System.Collections.IEnumerable;
                        if (ml != null) foreach (var m in ml) if (m != null) models.Add(m.ToString());
                        var cd = Json.Get(mj, "ctx") as IDictionary<string, object>;
                        if (cd != null) foreach (var kv in cd) { try { ctx[kv.Key] = Convert.ToDouble(kv.Value); } catch { } }
                        efforts = EffortMap(Json.Get(mj, "efforts"));
                    }
                    var s = Engine.Setup(key, model, models, ctx, efforts);
                    AddEvent(events, new Dictionary<string, object> {
                        { "t", "result" }, { "kind", "setup" }, { "ok", s.Ok }, { "tested", s.Tested }, { "default", s.Default },
                        { "models", s.Models }, { "message", Engine.ProtectText(s.Message) } });
                    return 0;
                }
                AddEvent(events, new Dictionary<string, object> { { "t", "result" }, { "kind", mode }, { "ok", false }, { "message", "Unknown worker mode." } });
                return 1;
            }
            catch (Exception e)
            {
                AddEvent(events, new Dictionary<string, object> { { "t", "result" }, { "kind", mode }, { "ok", false }, { "message", Engine.ProtectText("Unexpected error: " + e.Message) } });
                return 1;
            }
        }
    }

    class StepUi
    {
        public Ellipse Ring, Fill, Spin;
        public System.Windows.Shapes.Path Tick;
        public TextBlock Bang, Label, Detail;
        public DateTime? Started;
    }

    public class ModelItem
    {
        public string Name { get; set; }
        public string Note { get; set; }
    }

    public class Gui
    {
        public Window Window;
        readonly Dictionary<string, FrameworkElement> ui = new Dictionary<string, FrameworkElement>();
        string key = "";
        List<string> models = new List<string>();
        Dictionary<string, double> ctx = new Dictionary<string, double>();
        Dictionary<string, List<string>> efforts = new Dictionary<string, List<string>>();
        Dictionary<string, string> notes = new Dictionary<string, string>();
        string chosen = "";
        Process worker;
        string events;
        long pos;
        string mode = "";
        readonly Dictionary<string, StepUi> steps = new Dictionary<string, StepUi>();
        readonly List<string> logLines = new List<string>();
        readonly DispatcherTimer timer = new DispatcherTimer();
        Dictionary<string, object> pendingResult;
        bool busy;

        T U<T>(string name) where T : class { return ui[name] as T; }

        public Gui()
        {
            using (var s = typeof(Gui).Assembly.GetManifestResourceStream("ui.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Title = Brand.AppTitle;
            foreach (var n in new[] { "KeySub","PageKey","PageModels","PageProgress","PageDone","KeyPwd","KeyTxt","BtnShow","BtnContinue","KeyError","KeyBox",
                "ModelsSub","ModelsWarn","ModelsCount","ModelList","BtnSetup","BtnBackModels",
                "ProgTitle","ProgSub","StepsPanel","LogScroll","LogText",
                "DoneCircle","DoneTick","DoneBang","DoneTitle","DoneSub","DoneCard","DoneInfo","DoneHint","BtnDone","BtnRetry" })
            {
                ui[n] = (FrameworkElement)Window.FindName(n);
            }
            U<TextBlock>("KeySub").Text = "Connect the Codex app to " + Brand.Name + ". Paste your API key and we do the rest.";
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (ico != null) Window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            catch { }

            timer.Interval = TimeSpan.FromMilliseconds(350);
            timer.Tick += TimerTick;

            U<Button>("BtnShow").Click += (s, e) => ToggleShow();
            U<Button>("BtnContinue").Click += (s, e) => StartFetch();
            U<PasswordBox>("KeyPwd").KeyDown += (s, e) => { if (e.Key == Key.Return) StartFetch(); };
            U<TextBox>("KeyTxt").KeyDown += (s, e) => { if (e.Key == Key.Return) StartFetch(); };
            U<Button>("BtnBackModels").Click += (s, e) => ShowPage("PageKey");
            U<Button>("BtnSetup").Click += (s, e) => StartSetup();
            U<Button>("BtnDone").Click += (s, e) => Window.Close();
            U<Button>("BtnRetry").Click += (s, e) => { ShowPage("PageKey"); ClearKeyError(); };

            Window.Closing += (s, e) =>
            {
                if (busy)
                {
                    var r = MessageBox.Show("Setup is still running. Close anyway?", Brand.AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
                    try { if (worker != null && !worker.HasExited) worker.Kill(); } catch { }
                }
            };

            var shot = Environment.GetEnvironmentVariable("AGENTSII_SCREENSHOT_PAGE");
            if (!string.IsNullOrEmpty(shot))
            {
                Window.Topmost = true;
                Window.WindowStartupLocation = WindowStartupLocation.Manual; Window.Left = 40; Window.Top = 10;
                var demo = Brand.Known;
                if (shot == "models")
                {
                    notes = Engine.BakedNotes();
                    foreach (var m in demo) U<ListBox>("ModelList").Items.Add(new ModelItem { Name = m, Note = NoteFor(m) });
                    U<ListBox>("ModelList").SelectedIndex = 0;
                    U<TextBlock>("ModelsCount").Text = demo.Length + " available";
                    ShowPage("PageModels");
                }
                else if (shot == "progress")
                {
                    BuildSteps(new[,] { { "node", "Node.js" }, { "codex", "Codex CLI" }, { "config", "Codex settings" }, { "test", "Connection test" } });
                    SetStep("node", "done", "v22.12.0");
                    SetStep("codex", "running", "");
                    ShowPage("PageProgress");
                    foreach (var l in new[] {
                        new[] { "ok", "Node.js is installed (v22.12.0)" }, new[] { "info", "Installing Codex CLI..." },
                        new[] { "info", "This can take 1-3 minutes, please wait..." },
                        new[] { "dim", "   npm http fetch GET 200 https://registry.npmjs.org/@openai%2fcodex 412ms" },
                        new[] { "dim", "   npm http fetch GET 200 https://registry.npmjs.org/@openai%2fcodex-win32-x64 980ms" } }) AddLogLine(l[0], l[1]);
                }
                else if (shot == "done")
                {
                    ShowDone(true, "You're all set", "Close the Codex app and open it again. Your models are in the model list.",
                        new[] { new[] { "Default model", Brand.Recommended }, new[] { "Models added", demo.Length.ToString() }, new[] { "Provider", "moha (" + Brand.Name + ")" }, new[] { "Connection test", "Passed" } });
                }
            }

            Window.SourceInitialized += (s, e) => FitToScreen();
        }

        void FitToScreen()
        {
            try
            {
                var wa = SystemParameters.WorkArea;
                double maxH = wa.Height - 16, maxW = wa.Width - 16;
                if (Window.Height > maxH || Window.Width > maxW)
                {
                    double scale = Math.Min(maxH / Window.Height, maxW / Window.Width);
                    if (scale < 1 && scale > 0.5)
                    {
                        var root = Window.Content as FrameworkElement;
                        if (root != null) root.LayoutTransform = new ScaleTransform(scale, scale);
                        Window.Height = Math.Floor(Window.Height * scale);
                        Window.Width = Math.Floor(Window.Width * scale);
                    }
                }
                if (Window.WindowStartupLocation == WindowStartupLocation.Manual && Window.Top + Window.Height > wa.Bottom)
                    Window.Top = Math.Max(wa.Top, wa.Bottom - Window.Height);
            }
            catch { }
        }

        string NoteFor(string m)
        {
            string n;
            bool has = notes.TryGetValue(m, out n) && !string.IsNullOrEmpty(n);
            if (m == Brand.Recommended) return has ? "Recommended - " + n.ToLowerInvariant() : "Recommended";
            return has ? n : Brand.Name + " model";
        }

        static Brush Col(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }

        void ShowPage(string name)
        {
            foreach (var p in new[] { "PageKey", "PageModels", "PageProgress", "PageDone" })
                ui[p].Visibility = p == name ? Visibility.Visible : Visibility.Collapsed;
        }

        void ToggleShow()
        {
            var pwd = U<PasswordBox>("KeyPwd");
            var txt = U<TextBox>("KeyTxt");
            var btn = U<Button>("BtnShow");
            if (pwd.Visibility == Visibility.Visible)
            {
                txt.Text = pwd.Password;
                pwd.Visibility = Visibility.Collapsed; txt.Visibility = Visibility.Visible;
                btn.Content = "Hide"; txt.Focus();
            }
            else
            {
                pwd.Password = txt.Text;
                txt.Visibility = Visibility.Collapsed; pwd.Visibility = Visibility.Visible;
                btn.Content = "Show"; pwd.Focus();
            }
        }

        string KeyFromUi()
        {
            if (U<TextBox>("KeyTxt").Visibility == Visibility.Visible) return Engine.CleanKey(U<TextBox>("KeyTxt").Text);
            return Engine.CleanKey(U<PasswordBox>("KeyPwd").Password);
        }

        void ShowKeyError(string msg)
        {
            U<TextBlock>("KeyError").Text = msg;
            U<TextBlock>("KeyError").Visibility = Visibility.Visible;
            U<Border>("KeyBox").BorderBrush = Col("#FF3B30");
        }

        void ClearKeyError()
        {
            U<TextBlock>("KeyError").Visibility = Visibility.Collapsed;
            U<Border>("KeyBox").BorderBrush = Col("#E5E5EA");
        }

        // ---------- steps ----------

        Grid NewStepRow(string id, string label)
        {
            var g = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Grid { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
            var ring = new Ellipse { Stroke = Col("#D1D1D6"), StrokeThickness = 1.8 };
            var fill = new Ellipse { Visibility = Visibility.Collapsed };
            var tick = new System.Windows.Shapes.Path { Data = Geometry.Parse("M7,12.5 L10.5,16 L17,8.5"), Stroke = Brushes.White, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Collapsed };
            var bang = new TextBlock { Text = "!", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var spin = new Ellipse { Stroke = Col("#0071E3"), StrokeThickness = 2.4, Visibility = Visibility.Collapsed };
            spin.StrokeDashArray = new DoubleCollection { 3.2, 1.6 };
            var rot = new RotateTransform();
            spin.RenderTransform = rot; spin.RenderTransformOrigin = new Point(0.5, 0.5);
            var anim = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(0.9))) { RepeatBehavior = RepeatBehavior.Forever };
            rot.BeginAnimation(RotateTransform.AngleProperty, anim);
            foreach (var e in new UIElement[] { ring, fill, spin, tick, bang }) icon.Children.Add(e);
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            var lbl = new TextBlock { Text = label, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = Col("#8E8E93") };
            Grid.SetColumn(lbl, 1);
            g.Children.Add(lbl);

            var det = new TextBlock { Text = "", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = Col("#8E8E93"), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(det, 2);
            g.Children.Add(det);

            steps[id] = new StepUi { Ring = ring, Fill = fill, Tick = tick, Bang = bang, Spin = spin, Label = lbl, Detail = det };
            return g;
        }

        void SetStep(string id, string st, string detail)
        {
            StepUi s;
            if (!steps.TryGetValue(id, out s)) return;
            foreach (var e in new UIElement[] { s.Fill, s.Tick, s.Bang, s.Spin }) e.Visibility = Visibility.Collapsed;
            s.Ring.Visibility = Visibility.Visible;
            switch (st)
            {
                case "running":
                    s.Spin.Visibility = Visibility.Visible;
                    s.Label.Foreground = Col("#1D1D1F"); s.Label.FontWeight = FontWeights.SemiBold;
                    s.Started = DateTime.Now;
                    break;
                case "done":
                    s.Fill.Fill = Col("#34C759"); s.Fill.Visibility = Visibility.Visible; s.Tick.Visibility = Visibility.Visible; s.Ring.Visibility = Visibility.Collapsed;
                    s.Label.Foreground = Col("#1D1D1F"); s.Label.FontWeight = FontWeights.Normal;
                    if (s.Detail.Tag as string == "elapsed") { s.Detail.Text = ""; s.Detail.Tag = null; }
                    break;
                case "warn":
                    s.Fill.Fill = Col("#FF9F0A"); s.Fill.Visibility = Visibility.Visible; s.Bang.Visibility = Visibility.Visible; s.Ring.Visibility = Visibility.Collapsed;
                    s.Label.Foreground = Col("#1D1D1F");
                    break;
                case "error":
                    s.Fill.Fill = Col("#FF3B30"); s.Fill.Visibility = Visibility.Visible; s.Bang.Visibility = Visibility.Visible; s.Ring.Visibility = Visibility.Collapsed;
                    s.Label.Foreground = Col("#FF3B30");
                    break;
            }
            if (!string.IsNullOrEmpty(detail)) s.Detail.Text = detail;
        }

        void BuildSteps(string[,] list)
        {
            U<StackPanel>("StepsPanel").Children.Clear();
            steps.Clear();
            for (int i = 0; i < list.GetLength(0); i++) U<StackPanel>("StepsPanel").Children.Add(NewStepRow(list[i, 0], list[i, 1]));
        }

        void AddLogLine(string level, string msg)
        {
            string prefix = "";
            switch (level) { case "ok": prefix = "[OK] "; break; case "warn": prefix = "[!] "; break; case "error": prefix = "[ERROR] "; break; }
            logLines.Add(prefix + msg);
            if (logLines.Count > 400) logLines.RemoveAt(0);
            U<TextBlock>("LogText").Text = string.Join("\n", logLines);
            U<ScrollViewer>("LogScroll").ScrollToEnd();
        }

        // ---------- worker ----------

        static string QuoteArg(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        void StartWorkerJob(string m, string model, string modelsFile)
        {
            events = System.IO.Path.Combine(Engine.TempDir, "agentsii-events-" + Guid.NewGuid().ToString("N") + ".jsonl");
            pos = 0;
            mode = m;
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            var args = new List<string> { "--worker", m, "--events", events };
            if (modelsFile != null) { args.Add("--models"); args.Add(modelsFile); }
            var psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = string.Join(" ", args.Select(QuoteArg));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.EnvironmentVariables["MOHA_SETUP_KEY"] = key ?? "";
            psi.EnvironmentVariables["AGENTSII_WORKER"] = m;
            psi.EnvironmentVariables["AGENTSII_EVENTS"] = events;
            if (modelsFile != null) psi.EnvironmentVariables["AGENTSII_MODELS_FILE"] = modelsFile;
            if (model != null) psi.EnvironmentVariables["AGENTSII_MODEL"] = model;
            worker = Process.Start(psi);
            busy = true;
            timer.Start();
        }

        List<Dictionary<string, object>> ReadNewEvents()
        {
            var outList = new List<Dictionary<string, object>>();
            if (string.IsNullOrEmpty(events) || !File.Exists(events)) return outList;
            byte[] buf;
            try
            {
                using (var fs = new FileStream(events, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length <= pos) return outList;
                    fs.Seek(pos, SeekOrigin.Begin);
                    buf = new byte[fs.Length - pos];
                    int read = 0;
                    while (read < buf.Length) { int n = fs.Read(buf, read, buf.Length - read); if (n <= 0) break; read += n; }
                    pos += read;
                }
            }
            catch { return outList; }
            string txt = Encoding.UTF8.GetString(buf);
            int lastNl = txt.LastIndexOf('\n');
            if (lastNl < txt.Length - 1)
            {
                // incomplete last line: re-read it next time
                string rest = txt.Substring(lastNl + 1);
                pos -= Encoding.UTF8.GetByteCount(rest);
                txt = txt.Substring(0, lastNl + 1);
            }
            foreach (var l in txt.Split('\n'))
            {
                if (l.Trim().Length == 0) continue;
                var d = Json.Parse(l) as Dictionary<string, object>;
                if (d != null) outList.Add(d);
            }
            return outList;
        }

        static string S(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        static bool B(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is bool && (bool)v;
        }

        void HandleEvents()
        {
            foreach (var ev in ReadNewEvents())
            {
                switch (S(ev, "t"))
                {
                    case "log": AddLogLine(S(ev, "level"), S(ev, "msg")); break;
                    case "step": SetStep(S(ev, "id"), S(ev, "state"), S(ev, "detail")); break;
                    case "result": pendingResult = ev; break;
                }
            }
        }

        void TimerTick(object sender, EventArgs e)
        {
            HandleEvents();
            foreach (var s in steps.Values)
            {
                if (s.Spin.Visibility == Visibility.Visible && s.Started != null && (s.Detail.Text.Length == 0 || s.Detail.Tag as string == "elapsed"))
                {
                    int sec = (int)(DateTime.Now - s.Started.Value).TotalSeconds;
                    if (sec >= 5) { s.Detail.Text = sec + "s"; s.Detail.Tag = "elapsed"; }
                }
            }
            if (worker != null && worker.HasExited)
            {
                Thread.Sleep(150);
                HandleEvents();
                timer.Stop();
                worker = null;
                busy = false;
                var res = pendingResult;
                pendingResult = null;
                if (res == null) res = new Dictionary<string, object> { { "t", "result" }, { "kind", mode }, { "ok", false }, { "message", "The task stopped unexpectedly." } };
                CompleteJob(res);
                try { File.Delete(events); } catch { }
            }
        }

        // ---------- actions ----------

        void StartFetch()
        {
            var k = KeyFromUi();
            ClearKeyError();
            if (k.Length == 0) { ShowKeyError("Please paste your API key."); return; }
            if (k.Length < 8 || System.Text.RegularExpressions.Regex.IsMatch(k, @"\s")) { ShowKeyError("This does not look like a valid API key. Copy it again from " + Brand.Name + "."); return; }
            key = k;
            Engine.AddSecret(k);
            U<Button>("BtnContinue").IsEnabled = false;
            U<Button>("BtnContinue").Content = "Checking your key...";
            StartWorkerJob("fetch", null, null);
        }

        void StartSetup()
        {
            var sel = U<ListBox>("ModelList").SelectedItem as ModelItem;
            if (sel == null) return;
            chosen = sel.Name;
            var mf = System.IO.Path.Combine(Engine.TempDir, "agentsii-models-" + Guid.NewGuid().ToString("N") + ".json");
            var o = new Dictionary<string, object> { { "models", models }, { "ctx", ctx }, { "efforts", efforts } };
            File.WriteAllText(mf, Json.Serialize(o), new UTF8Encoding(false));
            logLines.Clear(); U<TextBlock>("LogText").Text = "";
            U<TextBlock>("ProgTitle").Text = "Setting up Codex";
            U<TextBlock>("ProgSub").Text = "Please keep this window open. Installing can take a few minutes.";
            BuildSteps(new[,] { { "node", "Node.js" }, { "codex", "Codex CLI" }, { "config", "Codex settings" }, { "test", "Connection test" } });
            ShowPage("PageProgress");
            AddLogLine("info", "Default model: " + chosen);
            StartWorkerJob("setup", chosen, mf);
        }

        static List<string> StrList(object o)
        {
            var r = new List<string>();
            var en = o as System.Collections.IEnumerable;
            if (en != null && !(o is string)) foreach (var x in en) if (x != null) r.Add(x.ToString());
            return r;
        }

        void CompleteJob(Dictionary<string, object> res)
        {
            string kind = S(res, "kind");
            if (kind == "fetch")
            {
                U<Button>("BtnContinue").IsEnabled = true;
                U<Button>("BtnContinue").Content = "Continue";
                if (!B(res, "ok"))
                {
                    ShowPage("PageKey");
                    ShowKeyError(S(res, "message"));
                    return;
                }
                models = StrList(Json.Get(res, "models"));
                ctx = new Dictionary<string, double>();
                var cd = Json.Get(res, "ctx") as IDictionary<string, object>;
                if (cd != null) foreach (var kv in cd) { try { ctx[kv.Key] = Convert.ToDouble(kv.Value); } catch { } }
                efforts = Program.EffortMap(Json.Get(res, "efforts"));
                notes = new Dictionary<string, string>();
                var nd = Json.Get(res, "notes") as IDictionary<string, object>;
                if (nd != null) foreach (var kv in nd) if (kv.Value != null) notes[kv.Key] = kv.Value.ToString();
                var list = U<ListBox>("ModelList");
                list.Items.Clear();
                foreach (var m in models) list.Items.Add(new ModelItem { Name = m, Note = NoteFor(m) });
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                U<TextBlock>("ModelsCount").Text = models.Count + " available";
                if (!B(res, "fetched"))
                {
                    U<TextBlock>("ModelsWarn").Text = S(res, "message");
                    U<TextBlock>("ModelsWarn").Visibility = Visibility.Visible;
                }
                else U<TextBlock>("ModelsWarn").Visibility = Visibility.Collapsed;
                ShowPage("PageModels");
                return;
            }
            if (kind == "setup")
            {
                if (!B(res, "ok"))
                {
                    ShowDone(false, "Setup did not finish", S(res, "message"), new string[0][]);
                    return;
                }
                var ms = StrList(Json.Get(res, "models"));
                var rows = new List<string[]> { new[] { "Default model", S(res, "default") }, new[] { "Models added", ms.Count.ToString() }, new[] { "Provider", "moha (" + Brand.Name + ")" } };
                if (B(res, "tested"))
                {
                    rows.Add(new[] { "Connection test", "Passed" });
                    ShowDone(true, "You're all set", "Close the Codex app and open it again. Your models are in the model list.", rows.ToArray());
                }
                else
                {
                    rows.Add(new[] { "Connection test", "Needs attention" });
                    ShowDone(false, "Almost done", "Settings were saved. " + S(res, "message"), rows.ToArray());
                }
            }
        }

        UIElement NewInfoRow(string label, string value, bool last)
        {
            var g = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var a = new TextBlock { Text = label, Foreground = Col("#6E6E73"), FontSize = 14.5 };
            var b = new TextBlock { Text = value, Foreground = Col("#1D1D1F"), FontSize = 14.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(16, 0, 0, 0) };
            Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
            var wrap = new StackPanel();
            wrap.Children.Add(g);
            if (!last) wrap.Children.Add(new Rectangle { Height = 1, Fill = Col("#F0F0F3") });
            return wrap;
        }

        void ShowDone(bool ok, string title, string sub, string[][] rows)
        {
            ShowPage("PageDone");
            U<TextBlock>("DoneTitle").Text = title;
            U<TextBlock>("DoneSub").Text = sub;
            var info = U<StackPanel>("DoneInfo");
            info.Children.Clear();
            for (int i = 0; i < rows.Length; i++) info.Children.Add(NewInfoRow(rows[i][0], rows[i][1], i == rows.Length - 1));
            U<Border>("DoneCard").Visibility = rows.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (ok)
            {
                U<Ellipse>("DoneCircle").Fill = Col("#34C759");
                U<System.Windows.Shapes.Path>("DoneTick").Visibility = Visibility.Visible; U<TextBlock>("DoneBang").Visibility = Visibility.Collapsed;
                U<Button>("BtnRetry").Visibility = Visibility.Collapsed;
                U<TextBlock>("DoneHint").Visibility = Visibility.Visible;
            }
            else
            {
                U<Ellipse>("DoneCircle").Fill = Col("#FF9F0A");
                U<System.Windows.Shapes.Path>("DoneTick").Visibility = Visibility.Collapsed; U<TextBlock>("DoneBang").Visibility = Visibility.Visible;
                U<Button>("BtnRetry").Visibility = Visibility.Visible;
                U<TextBlock>("DoneHint").Visibility = Visibility.Collapsed;
            }
        }
    }
}
