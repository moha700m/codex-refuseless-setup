// agentsii Codex / Claude Setup 2.3.0 -- entry point (GUI, or headless "--worker" mode used by the GUI and by tests)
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
            if (args.Contains("--bridge")) return Bridge.Run();             // the local relay for Claude (agentsii)
            if (args.Contains("--open-claude")) return ClaudeCopy.Open();    // the Claude (agentsii) shortcuts
            if (args.Contains("--remove-bridge")) return Bridge.Remove();    // remove Claude (agentsii) and the relay
            // Claude Code: back to the user's Claude account, or back to agentsii (no key needed).
            if (args.Contains("--use-claude-account")) { Engine.SwitchClaude(false); return 0; }
            if (args.Contains("--use-agentsii")) { var sr = Engine.SwitchClaude(true); return sr.Code ? 0 : 1; }
            // Codex: take agentsii out and give Codex back the settings it had before setup.
            if (!Brand.Claude && args.Contains("--restore-codex")) { var rr = Engine.RestoreCodex(); return rr.Ok ? 0 : 1; }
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

        static int RunWorker(string mode, string events, string modelsFile, string key)
        {
            Engine.LogCb = (l, m) => AddEvent(events, new Dictionary<string, object> { { "t", "log" }, { "level", l }, { "msg", m } });
            Engine.ProgressCb = (id, st, d) => AddEvent(events, new Dictionary<string, object> { { "t", "step" }, { "id", id }, { "state", st }, { "detail", d } });
            try
            {
                if (mode == "fetch")
                {
                    var r = Engine.GetRefuselessModels(key);
                    AddEvent(events, new Dictionary<string, object> {
                        { "t", "result" }, { "kind", "fetch" }, { "ok", r.Ok }, { "keyError", r.KeyError }, { "fetched", r.Fetched },
                        { "models", r.Models }, { "ctx", r.Ctx }, { "message", Engine.ProtectText(r.Message) } });
                    return 0;
                }
                if (mode == "setup")
                {
                    string model = Environment.GetEnvironmentVariable("AGENTSII_MODEL");
                    var models = new List<string>();
                    var ctx = new Dictionary<string, double>();
                    if (!string.IsNullOrEmpty(modelsFile) && File.Exists(modelsFile))
                    {
                        var mj = Json.Parse(File.ReadAllText(modelsFile));
                        var ml = Json.Get(mj, "models") as System.Collections.IEnumerable;
                        if (ml != null) foreach (var m in ml) if (m != null) models.Add(m.ToString());
                        var cd = Json.Get(mj, "ctx") as IDictionary<string, object>;
                        if (cd != null) foreach (var kv in cd) { try { ctx[kv.Key] = Convert.ToDouble(kv.Value); } catch { } }
                    }
                    var s = Engine.Setup(key, model, models, ctx);
                    AddEvent(events, new Dictionary<string, object> {
                        { "t", "result" }, { "kind", "setup" }, { "ok", s.Ok }, { "tested", s.Tested }, { "default", s.Default },
                        { "fast", s.Fast }, { "desktop", s.DesktopFile }, { "bridge", s.Bridge }, { "copyReady", s.CopyReady }, { "copyVersion", s.CopyVersion },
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
        string desktopFile = "";
        bool copyReady; // Claude (agentsii), the second Claude app, is ready to open

        static string[,] StepList()
        {
            if (Brand.Claude) return new[,] { { "desktop", "Claude (agentsii) app" }, { "node", "Node.js" }, { "claude", "Claude Code" }, { "config", "Claude settings" }, { "test", "Connection test" } };
            return new[,] { { "node", "Node.js" }, { "codex", "Codex CLI" }, { "config", "Codex settings" }, { "test", "Connection test" } };
        }

        const string ClaudeDoneSub = "Open Claude (agentsii) from the Start menu or your desktop and pick a model. Claude Code: run claude in a new terminal (/model).";
        const string ClaudeDoneHintReady = "Claude (agentsii) is a second Claude app with its own data. Your own Claude app and its sign-in are not changed.";
        const string ClaudeDoneHint = "To use agentsii in a Claude app by hand: Help > Troubleshooting > Enable Developer Mode, then Developer > Configure Third-Party Inference > Import configuration. Pick the file, click Apply Changes, then Relaunch now.";

        T U<T>(string name) where T : class { return ui[name] as T; }

        public Gui()
        {
            using (var s = typeof(Gui).Assembly.GetManifestResourceStream("ui.xaml"))
                Window = (Window)XamlReader.Load(s);
            foreach (var n in new[] { "PageKey","PageModels","PageProgress","PageDone","KeyPwd","KeyTxt","BtnShow","BtnContinue","KeyError","KeyBox",
                "ModelsSub","ModelsWarn","ModelsCount","ModelList","BtnSetup","BtnBackModels",
                "ProgTitle","ProgSub","StepsPanel","LogScroll","LogText",
                "DoneCircle","DoneTick","DoneBang","DoneTitle","DoneSub","DoneCard","DoneInfo","DoneHint","BtnDone","BtnRetry",
                "KeyTitle","KeySub","BtnDesktop","BtnSwitch" })
            {
                ui[n] = (FrameworkElement)Window.FindName(n);
            }
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (ico != null) Window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            catch { }

            Window.Title = Brand.AppName;
            if (Brand.Claude)
            {
                U<TextBlock>("KeyTitle").Text = "Claude Setup";
                U<TextBlock>("KeySub").Text = "Adds Claude (agentsii), a second Claude app on agentsii models, and sets up Claude Code. Your own Claude app stays as it is. Paste your API key and we do the rest.";
                U<TextBlock>("ModelsSub").Text = "This becomes the default. All models stay available in Claude (agentsii) and in Claude Code (/model).";
                U<Button>("BtnSetup").Content = "Set up Claude";
                U<TextBlock>("ProgTitle").Text = "Setting up Claude";
                U<TextBlock>("DoneHint").Text = ClaudeDoneHint;
                // The Claude done page has one more button and a longer hint: make it compact so Done fits without scrolling.
                var badge = U<Ellipse>("DoneCircle").Parent as FrameworkElement;
                if (badge != null) { badge.LayoutTransform = new ScaleTransform(0.72, 0.72); badge.Margin = new Thickness(0, 8, 0, 0); }
                U<TextBlock>("DoneTitle").Margin = new Thickness(0, 12, 0, 0);
                U<Border>("DoneCard").Margin = new Thickness(0, 16, 0, 0);
                U<TextBlock>("DoneHint").Margin = new Thickness(10, 10, 10, 0);
                U<Button>("BtnDesktop").Margin = new Thickness(0, 12, 0, 0);
            }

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
            U<Button>("BtnDesktop").Click += (s, e) => { if (copyReady) OpenCopy(); else ShowDesktopFile(); };
            U<Button>("BtnSwitch").Click += (s, e) => { if (Brand.Claude) DoSwitch(); else DoRestore(); };
            RefreshSwitch();

            Window.Closing += (s, e) =>
            {
                if (busy)
                {
                    var r = MessageBox.Show("Setup is still running. Close anyway?", Brand.AppName, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
                    try { if (worker != null && !worker.HasExited) worker.Kill(); } catch { }
                }
            };

            var shot = Environment.GetEnvironmentVariable("AGENTSII_SCREENSHOT_PAGE");
            if (!string.IsNullOrEmpty(shot))
            {
                Window.Topmost = true;
                Window.WindowStartupLocation = WindowStartupLocation.Manual; Window.Left = 40; Window.Top = 10;
                var demo = new[] { "glm-5.3-abliterated", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated", "deepseek-v4.1-flash-fast", "minimax-m3.1-flash" };
                if (shot == "models")
                {
                    foreach (var m in demo) U<ListBox>("ModelList").Items.Add(new ModelItem { Name = m, Note = m == "glm-5.3-abliterated" ? "Recommended" : "agentsii model" });
                    U<ListBox>("ModelList").SelectedIndex = 0;
                    U<TextBlock>("ModelsCount").Text = "5 available";
                    ShowPage("PageModels");
                }
                else if (shot == "progress")
                {
                    BuildSteps(StepList());
                    if (Brand.Claude) { U<TextBlock>("ProgTitle").Text = "Setting up Claude"; SetStep("desktop", "done", "Copied"); }
                    SetStep("node", "done", "v22.12.0");
                    SetStep(Brand.CliId, "running", "");
                    ShowPage("PageProgress");
                    string pkg = Brand.Claude ? "@anthropic-ai%2fclaude-code" : "@openai%2fcodex";
                    foreach (var l in new[] {
                        new[] { "ok", "Node.js is installed (v22.12.0)" }, new[] { "info", "Installing " + (Brand.Claude ? "Claude Code" : "Codex CLI") + "..." },
                        new[] { "info", "This can take 1-3 minutes, please wait..." },
                        new[] { "dim", "   npm http fetch GET 200 https://registry.npmjs.org/" + pkg + " 412ms" },
                        new[] { "dim", "   npm http fetch GET 200 https://registry.npmjs.org/" + pkg + "-win32-x64 980ms" } }) AddLogLine(l[0], l[1]);
                }
                else if (shot == "done" && Brand.Claude)
                {
                    desktopFile = System.IO.Path.Combine(Engine.ClaudeDir, Engine.DesktopFileName);
                    copyReady = true;
                    U<TextBlock>("DoneHint").Text = ClaudeDoneHintReady;
                    ShowDone(true, "You're all set", ClaudeDoneSub,
                        new[] { new[] { "Default model", "glm-5.3-abliterated" }, new[] { "Models added", "10" }, new[] { "Background model", "deepseek-v4.1-flash-abliterated-fast" }, new[] { "Claude (agentsii) app", "Ready" }, new[] { "Connection test", "Passed" } });
                }
                else if (shot == "done")
                {
                    ShowDone(true, "You're all set", "Close the Codex app and open it again. Your models are in the model list.",
                        new[] { new[] { "Default model", "glm-5.3-abliterated" }, new[] { "Models added", "5" }, new[] { "Provider", "agentsii" }, new[] { "Connection test", "Passed" } });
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

        static Brush Col(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }

        void ShowPage(string name)
        {
            foreach (var p in new[] { "PageKey", "PageModels", "PageProgress", "PageDone" })
                ui[p].Visibility = p == name ? Visibility.Visible : Visibility.Collapsed;
            if (name == "PageKey") RefreshSwitch();
        }

        // ---------- Claude Code: switch between the user's Claude account and agentsii ----------
        // The Claude apps need no switch: Claude (agentsii) is always on agentsii, the user's own Claude app on their account.

        bool? switchState; // true: Claude Code is on agentsii now. false: on the account, can go back. null: not set up.

        void RefreshSwitch()
        {
            var b = U<Button>("BtnSwitch");
            switchState = null;
            if (!Brand.Claude)
            {
                // Codex: "Restore the original Codex" while any part of agentsii is in Codex
                bool has = false;
                try { has = Engine.CodexHasAgentsii(); } catch { }
                b.Content = "Restore the original Codex";
                b.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            try { switchState = Engine.ClaudeOnRefuseless(); } catch { }
            if (switchState == null) { b.Visibility = Visibility.Collapsed; return; }
            b.Content = switchState.Value ? "Claude Code: use my Claude account instead" : "Claude Code: switch back to agentsii";
            b.Visibility = Visibility.Visible;
        }

        void DoSwitch()
        {
            if (busy || switchState == null) return;
            bool toRefuseless = !switchState.Value;
            var q = toRefuseless
                ? "Switch Claude Code (the claude command) back to agentsii?"
                : "Switch Claude Code (the claude command) to your Claude account?\n\nClaude (agentsii) stays on agentsii, and your own Claude app stays on your account. Your agentsii setup is kept, so you can switch back here at any time.";
            if (MessageBox.Show(q, Brand.AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            busy = true;
            var b = U<Button>("BtnSwitch");
            b.IsEnabled = false;
            b.Content = "Switching...";
            U<Button>("BtnContinue").IsEnabled = false;
            var t = new Thread(() =>
            {
                Engine.SwitchResult r = null;
                string err = null;
                try { r = Engine.SwitchClaude(toRefuseless); }
                catch (Exception ex) { err = Engine.ProtectText(ex.Message); }
                Window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    b.IsEnabled = true;
                    U<Button>("BtnContinue").IsEnabled = true;
                    RefreshSwitch();
                    if (err != null) MessageBox.Show("Could not switch: " + err, Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                    else MessageBox.Show(SwitchDoneText(toRefuseless, r), Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------- Codex: back to the original ----------

        void DoRestore()
        {
            if (busy) return;
            var q = "Restore the original Codex?\n\nThis removes agentsii from Codex: its models, its settings and your saved API key. " +
                "Codex gets back the settings it had before setup.\n\nCodex itself, Node.js, your Codex sign-in and your chats stay.";
            if (MessageBox.Show(q, Brand.AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            busy = true;
            var b = U<Button>("BtnSwitch");
            b.IsEnabled = false;
            b.Content = "Restoring...";
            U<Button>("BtnContinue").IsEnabled = false;
            var t = new Thread(() =>
            {
                Engine.RestoreResult r = null;
                string err = null;
                try { r = Engine.RestoreCodex(); }
                catch (Exception ex) { err = Engine.ProtectText(ex.Message); }
                Window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    b.IsEnabled = true;
                    U<Button>("BtnContinue").IsEnabled = true;
                    RefreshSwitch();
                    if (err != null) MessageBox.Show("Could not restore Codex: " + err, Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                    else MessageBox.Show(RestoreDoneText(r), Brand.AppName, MessageBoxButton.OK, r.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        static string RestoreDoneText(Engine.RestoreResult r)
        {
            if (r.Done.Count == 0 && r.Problems.Count == 0) return "Codex has no agentsii settings: it is already the original Codex.";
            var sb = new StringBuilder();
            sb.Append(r.Ok ? "Done. Codex is back to the original.\n" : "Codex is only partly restored. These could not be changed:\n");
            foreach (var p in r.Problems) sb.Append("\n- " + p);
            if (r.Problems.Count > 0) sb.Append("\n");
            if (r.Config == "restored") sb.Append("\nYour own Codex settings from before setup are back.");
            else if (r.Config == "cleaned") sb.Append("\nagentsii was taken out of your Codex settings. Your other settings stay.");
            else if (r.Config == "removed") sb.Append("\nThe agentsii settings were removed, so Codex uses its normal settings.");
            sb.Append("\n\nClose the Codex app and open it again (and any codex window in a terminal). If Codex asks you to sign in, use your ChatGPT or OpenAI account.");
            sb.Append("\n\nCodex itself, Node.js, your Codex sign-in and your chats were not changed. To use agentsii again, run this setup with your key.");
            return sb.ToString();
        }

        static string SwitchDoneText(bool toRefuseless, Engine.SwitchResult r)
        {
            var sb = new StringBuilder();
            if (toRefuseless)
            {
                sb.Append(r.Code ? "Done. Claude Code uses agentsii again: open a new terminal and run claude.\n" : "Claude Code had nothing to switch.\n");
                if (!r.BridgeOk) sb.Append("\nThe local bridge did not start. If Claude (agentsii) cannot connect, run this setup again with your key.\n");
            }
            else
            {
                sb.Append(r.Code ? "Done. Claude Code uses your Claude account again: open a new terminal and run claude. If it asks, sign in with /login.\n"
                    : "Claude Code was already on your Claude account.\n");
                if (r.Desktop) sb.Append(r.DesktopRestarted ? "\nYour own Claude app is back on your Claude account (it was restarted).\n" : "\nYour own Claude app is back on your Claude account.\n");
                sb.Append("\nClaude (agentsii) stays on agentsii. To switch Claude Code back, open this app and click \"Claude Code: switch back to agentsii\".");
            }
            return sb.ToString().TrimEnd();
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
            if (k.Length < 8 || System.Text.RegularExpressions.Regex.IsMatch(k, @"\s")) { ShowKeyError("This does not look like a valid API key. Copy it again."); return; }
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
            var o = new Dictionary<string, object> { { "models", models }, { "ctx", ctx } };
            File.WriteAllText(mf, Json.Serialize(o), new UTF8Encoding(false));
            logLines.Clear(); U<TextBlock>("LogText").Text = "";
            U<TextBlock>("ProgTitle").Text = Brand.Claude ? "Setting up Claude" : "Setting up Codex";
            U<TextBlock>("ProgSub").Text = Brand.Claude ? "Please keep this window open. Getting the Claude app and installing can take a few minutes."
                : "Please keep this window open. Installing can take a few minutes.";
            BuildSteps(StepList());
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
                var list = U<ListBox>("ModelList");
                list.Items.Clear();
                foreach (var m in models) list.Items.Add(new ModelItem { Name = m, Note = m == "glm-5.3-abliterated" ? "Recommended" : "agentsii model" });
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
                if (Brand.Claude)
                {
                    desktopFile = S(res, "desktop");
                    copyReady = B(res, "copyReady");
                    U<TextBlock>("DoneHint").Text = copyReady ? ClaudeDoneHintReady : ClaudeDoneHint;
                    var crows = new List<string[]> { new[] { "Default model", S(res, "default") }, new[] { "Models added", ms.Count.ToString() }, new[] { "Background model", S(res, "fast") },
                        new[] { "Claude (agentsii) app", copyReady ? "Ready" : "Not ready (see log)" } };
                    crows.Add(new[] { "Connection test", B(res, "tested") ? "Passed" : "Needs attention" });
                    if (B(res, "tested") && copyReady) ShowDone(true, "You're all set", ClaudeDoneSub, crows.ToArray());
                    else ShowDone(false, "Almost done", "Settings were saved. " + S(res, "message"), crows.ToArray());
                    return;
                }
                var rows = new List<string[]> { new[] { "Default model", S(res, "default") }, new[] { "Models added", ms.Count.ToString() }, new[] { "Provider", "agentsii" } };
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

        // Opens Claude (agentsii) through its launcher, as its shortcuts do.
        void OpenCopy()
        {
            try
            {
                var exe = File.Exists(Bridge.ExePath) ? Bridge.ExePath : Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo(exe, "--open-claude");
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception e) { MessageBox.Show("Could not open Claude (agentsii): " + Engine.ProtectText(e.Message), Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Error); }
        }

        void ShowDesktopFile()
        {
            try
            {
                if (!string.IsNullOrEmpty(desktopFile) && File.Exists(desktopFile))
                    Process.Start("explorer.exe", "/select,\"" + desktopFile + "\"");
                else if (Directory.Exists(Engine.ClaudeDir))
                    Process.Start("explorer.exe", "\"" + Engine.ClaudeDir + "\"");
            }
            catch { }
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
            // Claude: "Open Claude (agentsii)" when it is ready; otherwise the import file, a way to set up a Claude app by hand.
            var bd = U<Button>("BtnDesktop");
            bool fileThere = Brand.Claude && !string.IsNullOrEmpty(desktopFile) && File.Exists(desktopFile);
            bd.Content = copyReady ? "Open Claude (agentsii)" : "Show the Claude Desktop file";
            bd.Style = Window.TryFindResource(copyReady ? "BlueBtn" : "GhostBtn") as Style ?? bd.Style;
            bd.Visibility = Brand.Claude && (copyReady || fileThere) ? Visibility.Visible : Visibility.Collapsed;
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
                U<TextBlock>("DoneHint").Visibility = Brand.Claude && (copyReady || fileThere) ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}
