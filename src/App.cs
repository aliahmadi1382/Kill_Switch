using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Kill Switch")]
[assembly: AssemblyProduct("Kill Switch")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace KillSwitch
{
    static class Program
    {
#if DEMO
        static readonly string ShowEvent = "Local\\KillSwitchDemo" + Process.GetCurrentProcess().Id;
#else
        const string ShowEvent = "Local\\KillSwitchShow";
#endif

        [STAThread]
        static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "";
            if (mode == "--service") { ServiceBase.Run(new GuardService()); return 0; }
            if (mode == "--install" && args.Length == 2) return Guarded(delegate { Installer.Install(args[1]); });
            if (mode == "--uninstall")
            {
                if (!IsAdmin())
                {
                    if (MessageBox.Show("Uninstall Kill Switch? Your protected apps will then connect without a VPN too.", "Kill Switch",
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return 1;
                    return Elevate("--uninstall");
                }
                return Guarded(Installer.Uninstall);
            }

            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent, out first))
            {
                if (!first) { if (mode != "--tray") show.Set(); return 0; }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var ui = new Ui(app);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(ui.Show)); }, null, -1, false);
                if (mode != "--tray") ui.Show();
#if DEMO
                if (mode == "--shot") ui.Demo(args[1], args[2], args.Length > 3);
#endif
                return app.Run();
            }
        }

        static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        static int Guarded(Action action)
        {
            try { action(); return 0; }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, "Kill Switch", MessageBoxButton.OK, MessageBoxImage.Error);
                return 2;
            }
        }

        /// <summary>Runs this program elevated. Returns 1 when the user declines the UAC prompt.</summary>
        public static int Elevate(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, args) { Verb = "runas", UseShellExecute = true }))
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return 1; throw; }
        }
    }

    sealed class Ui
    {
        readonly Application app;
        readonly Window window;
        readonly Forms.NotifyIcon tray;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        Status status;
        string shown;
        bool busy, wasCut, demo;
        List<AppRule> catalog;
        string sheet;
        readonly Flow flow = new Flow();
        readonly SolidColorBrush panel = new SolidColorBrush(Color.FromRgb(0x56, 0x63, 0x5E));
        static readonly ImageSource browserIcon = Flow.BrowserIcon();
        Action onYes;

        T Get<T>(string name) where T : class { return (T)window.FindName(name); }

        public Ui(Application application)
        {
            app = application;
            Theme(); // the window's XAML needs the colours to exist already
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml")) window = (Window)XamlReader.Load(s);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("App.ico"))
                window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            SystemEvents.UserPreferenceChanged += delegate { app.Dispatcher.BeginInvoke(new Action(Theme)); };

            Get<Border>("FlowHost").Child = flow;
            Get<Border>("Panel").Background = panel;

            window.Closing += (s, e) => { e.Cancel = true; window.Hide(); };
            window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (Get<Grid>("Ask").IsVisible) CloseAsk(); else CloseSheet();
            };
            Click("Minimize", delegate { window.WindowState = WindowState.Minimized; });
            Click("CloseBtn", delegate { window.Hide(); });
            Click("AddBtn", OpenPicker);
            Click("VpnBtn", OpenVpns);
            Click("SheetClose", CloseSheet);
            Click("Browse", BrowseExe);
            Click("InstallBtn", Install);
            Click("AskNo", CloseAsk);
            Click("AskYes", delegate { var a = onYes; CloseAsk(); if (a != null) a(); });
            Get<TextBox>("Search").TextChanged += delegate { FillPicker(); };
            var master = Get<CheckBox>("Master");
            master.Click += delegate
            {
                bool on = master.IsChecked == true;
                master.IsChecked = !on; // the service's answer decides what the switch shows
                if (on) Send(new Request { Cmd = "enable", On = true });
                else Confirm("Turn protection off?", "Until you turn it back on, every app can connect without the VPN and see your real IP address.",
                    "Turn off", delegate { Send(new Request { Cmd = "enable", On = false }); });
            };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open", null, delegate { Show(); });
            menu.Items.Add("Close window and icon (protection stays on)", null, delegate { tray.Visible = false; app.Shutdown(); });
            tray = new Forms.NotifyIcon { Text = "Kill Switch", ContextMenuStrip = menu, Visible = true };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("App.ico")) tray.Icon = new System.Drawing.Icon(s, 16, 16);
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Show(); };
            tray.BalloonTipClicked += delegate { Show(); };

            timer.Tick += delegate { if (!demo) Send(new Request { Cmd = "status" }, true); };
            timer.Start();
            Send(new Request { Cmd = "status" }, true);
        }

        void Click(string name, Action a) { Get<Button>(name).Click += delegate { a(); }; }

        public void Show()
        {
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        // ---- service -------------------------------------------------------------------------

        async void Send(Request r, bool quiet = false)
        {
            if (quiet && busy) return;
            busy = true;
            try
            {
                var s = await Task.Run(() => Client.Send(r));
                Render(s);
            }
            catch (InvalidOperationException e) { if (!quiet) Tell("That didn't work", e.Message); }
            catch (Exception)
            {
                Render(null);
                if (!quiet) Tell("The protection service didn't answer", "Nothing was changed. If this keeps happening, restart Windows.");
            }
            finally { busy = false; }
        }

        void Install()
        {
            string sid;
            using (var id = WindowsIdentity.GetCurrent()) sid = id.User.Value;
            Get<Button>("InstallBtn").IsEnabled = false;
            Task.Run(() => Program.Elevate("--install " + sid)).ContinueWith(t =>
            {
                Get<Button>("InstallBtn").IsEnabled = true;
                if (t.IsFaulted) { Tell("Installation failed", t.Exception.GetBaseException().Message); return; }
                if (t.Result != 0) return;
                if (string.Equals(Assembly.GetExecutingAssembly().Location, Installer.Exe, StringComparison.OrdinalIgnoreCase)) return;
                // Continue in the installed copy, started once this one has released the single-instance handle.
                tray.Visible = false;
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 2 127.0.0.1 >nul & start \"\" \"" + Installer.Exe + "\"") { CreateNoWindow = true, UseShellExecute = false });
                app.Shutdown();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---- rendering -----------------------------------------------------------------------

        static string Count(int n, string one) { return n + " " + one + (n == 1 ? "" : "s"); }

        void Render(Status s)
        {
            string json = s == null ? "none" + Installer.IsInstalled : Json.Write(s);
            if (json == shown) return;
            shown = json;
            status = s;
            bool installed = s != null || Installer.IsInstalled;
            int count = s == null ? 0 : s.Apps.Count;
            bool sites = s != null && s.Anthropic, any = count > 0 || sites;
            bool cut = s != null && s.Enabled && !s.VpnUp && any;
            string closed = string.Join(" and ", new[] { sites ? "Anthropic sites" : null, count > 0 ? Count(count, "app") : null }.Where(x => x != null));
            string head, detail, color;
            if (!installed) { head = "One step left"; detail = "Install the protection service once. Windows will ask for permission."; color = "#56635E"; }
            else if (s == null) { head = "Service not answering"; detail = "Apps you already protected stay offline until it is back."; color = "#8A5A12"; }
            else if (s.Error != null) { head = "Not fully protected"; detail = "Windows rejected the last change. Trying again: " + s.Error; color = "#8A5A12"; }
            else if (!s.Enabled) { head = "Protection is off"; detail = "Apps connect with or without the VPN."; color = "#56635E"; }
            else if (!any) { head = s.VpnUp ? "VPN connected" : "No VPN"; detail = "Add the apps that should never see your real IP address."; color = "#56635E"; }
            else if (s.VpnUp)
            {
                head = "Protected";
                detail = closed + " can only go out through " + string.Join(", ", s.Tunnels.Where(t => t.Up && t.Trusted).Select(t => t.Name)) + ".";
                color = "#0E6A54";
            }
            else { head = "VPN is down"; detail = closed + (!sites && count == 1 ? " is" : " are") + " offline until the VPN is back."; color = "#A8352A"; }

            if (Get<TextBlock>("Headline").Text != head) Enter(Get<TextBlock>("Headline"));
            Get<TextBlock>("Headline").Text = head;
            Get<TextBlock>("Detail").Text = detail;
            var to = (Color)ColorConverter.ConvertFromString(color);
            if (Animate) panel.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(420)) { EasingFunction = new QuadraticEase() });
            else panel.Color = to;

            var master = Get<CheckBox>("Master");
            master.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
            master.IsChecked = s != null && s.Enabled;
            Get<Border>("FlowHost").Visibility = s != null && any && s.Error == null ? Visibility.Visible : Visibility.Collapsed;
            if (s != null)
            {
                flow.SetGate(!s.Enabled ? Gate.Bypassed : s.VpnUp ? Gate.Open : Gate.Shut);
                ShowSources(s);
            }

            var list = Get<StackPanel>("Apps");
            list.Children.Clear();
            if (s != null) list.Children.Add(SitesRow(s));
            if (s != null) foreach (var a in s.Apps) list.Children.Add(AppRow(a, s));
            Get<UIElement>("Empty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<UIElement>("EmptyTitle").Visibility = Get<UIElement>("EmptyText").Visibility = s != null ? Visibility.Visible : Visibility.Collapsed;
            Get<UIElement>("InstallBtn").Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
            Get<UIElement>("ListTitle").Visibility = Get<UIElement>("AddBtn").Visibility = Get<UIElement>("VpnBtn").Visibility = s != null ? Visibility.Visible : Visibility.Collapsed;

            string tip = "Kill Switch: " + head;
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            if (cut && !wasCut && !demo) tray.ShowBalloonTip(5000, "VPN is down", closed + (!sites && count == 1 ? " is" : " are") + " offline until it is back.", Forms.ToolTipIcon.Warning);
            wasCut = cut;
            if (sheet == "vpn") FillVpns();
        }

        UIElement AppRow(AppRule a, Status s)
        {
            string state = !s.Enabled ? "Not protected"
                : a.Files == 0 ? "No files found for this app"
                : s.VpnUp ? "Through VPN only" : "Offline";
            var remove = new Button { Style = (Style)window.Resources["Quiet"], Content = "Remove" };
            remove.SetResourceReference(Control.ForegroundProperty, "Muted");
            AutomationProperties.SetName(remove, "Remove " + a.Name);
            remove.Click += delegate
            {
                Confirm("Stop protecting " + a.Name + "?", "It will connect even when the VPN is down.", "Stop protecting",
                    delegate { Send(new Request { Cmd = "remove", Key = a.Id }); });
            };
            var row = Row(a.Name, state, IconFor(a.Icon), remove);
            row.ToolTip = Count(a.Files, "program file") + " covered";
            return row;
        }

        /// <summary>Anthropic in every browser: one switch, always listed first.</summary>
        UIElement SitesRow(Status s)
        {
            var toggle = new CheckBox { Style = (Style)window.Resources["Switch"], IsChecked = s.Anthropic, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, "Protect Claude in every browser");
            toggle.Click += delegate
            {
                bool on = toggle.IsChecked == true;
                toggle.IsChecked = !on;
                if (on) Send(new Request { Cmd = "anthropic", On = true });
                else Confirm("Stop protecting Claude in browsers?", "claude.ai and the Claude extension will connect without the VPN too and see your real IP address.",
                    "Stop protecting", delegate { Send(new Request { Cmd = "anthropic", On = false }); });
            };
            string state = !s.Enabled || !s.Anthropic ? "Not protected" : s.VpnUp ? "Through VPN only" : "Offline";
            var row = Row("Claude in every browser", state, new Image { Source = browserIcon, Width = 30, Height = 30 }, toggle);
            row.ToolTip = "claude.ai, the Claude extension and the API, in any app. Other sites are not affected.";
            return row;
        }

        static bool Animate { get { return SystemParameters.ClientAreaAnimation; } }

        static void Enter(TextBlock text)
        {
            if (!Animate) return;
            var move = new TranslateTransform();
            text.RenderTransform = move;
            var ease = new CubicEase();
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            text.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        }

        /// <summary>Puts the icons of what is protected at the start of the animated path.</summary>
        void ShowSources(Status s)
        {
            int room = s.Anthropic ? 3 : 4, extra = s.Apps.Count > room ? s.Apps.Count - room + 1 : 0;
            var paths = s.Apps.Take(s.Apps.Count - extra).Select(a => a.Icon).ToList();
            bool sites = s.Anthropic;
            var now = paths.Select(Catalog.Cached).ToList(); // draw at once; missing icons follow
            if (sites) now.Insert(0, browserIcon);
            flow.SetSources(now, extra);
            if (paths.All(p => Catalog.Cached(p) != null)) return;
            Task.Run(() => paths.Select(Catalog.Icon).ToList()).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                if (sites) t.Result.Insert(0, browserIcon);
                flow.SetSources(t.Result, extra);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static Image IconFor(string source)
        {
            var image = new Image { Width = 30, Height = 30, Source = Catalog.Cached(source) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (image.Source != null) return image;
            Task.Run(() => Catalog.Icon(source)).ContinueWith(t => { if (!t.IsFaulted) image.Source = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
            return image;
        }

        Border Row(string title, string subtitle, UIElement icon, UIElement action)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(icon == null ? 0 : 14, 0, 10, 0) };
            text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (subtitle != null)
                text.Children.Add(new TextBlock { Text = subtitle, Style = (Style)window.Resources["MutedText"], TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            if (icon != null) grid.Children.Add(icon);
            Grid.SetColumn(text, 1); grid.Children.Add(text);
            Grid.SetColumn(action, 2); grid.Children.Add(action);
            var border = new Border { Child = grid, Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, 0, 0, 1) };
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            return border;
        }

        // ---- sheets --------------------------------------------------------------------------

        void OpenSheet(string kind, string title, string text)
        {
            sheet = kind;
            Get<TextBlock>("SheetTitle").Text = title;
            Get<TextBlock>("SheetText").Text = text;
            Get<UIElement>("SearchBox").Visibility = Get<UIElement>("Browse").Visibility = kind == "apps" ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("SheetList").Children.Clear();
            Get<UIElement>("Home").IsEnabled = Get<UIElement>("Panel").IsEnabled = false;
            Get<UIElement>("Sheet").Visibility = Visibility.Visible;
        }

        void CloseSheet()
        {
            sheet = null;
            Get<UIElement>("Home").IsEnabled = Get<UIElement>("Panel").IsEnabled = true;
            Get<UIElement>("Sheet").Visibility = Visibility.Collapsed;
        }

        void OpenPicker()
        {
            OpenSheet("apps", "Add an app", "To protect other websites, add your browser. Every site in it will then need the VPN.");
            Get<TextBox>("Search").Text = "";
            Get<TextBox>("Search").Focus();
            catalog = null;
            FillPicker();
            var t = new Thread(delegate ()
            {
                List<AppRule> found;
                try { found = Catalog.Load(); } catch { found = new List<AppRule>(); }
                app.Dispatcher.BeginInvoke(new Action(delegate { catalog = found; if (sheet == "apps") FillPicker(); }));
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void FillPicker()
        {
            string query = Get<TextBox>("Search").Text.Trim();
            Get<UIElement>("SearchHint").Visibility = Get<TextBox>("Search").Text == "" ? Visibility.Visible : Visibility.Collapsed;
            var list = Get<StackPanel>("SheetList");
            list.Children.Clear();
            if (catalog == null) { list.Children.Add(Note("Looking for apps…")); return; }
            var taken = new HashSet<string>(status == null ? new string[0] : status.Apps.Select(a => a.Id));
            foreach (var a in catalog.Where(a => !taken.Contains(a.Id) && a.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0))
            {
                var rule = a;
                var add = new Button { Style = (Style)window.Resources["Btn"], Content = "Add" };
                AutomationProperties.SetName(add, "Add " + a.Name);
                add.Click += delegate { AddApp(rule); };
                list.Children.Add(Row(a.Name, null, IconFor(a.Icon), add));
            }
            if (list.Children.Count == 0) list.Children.Add(Note("No app with that name. You can choose its .exe file instead."));
        }

        TextBlock Note(string text) { return new TextBlock { Text = text, Style = (Style)window.Resources["MutedText"], Margin = new Thickness(0, 14, 0, 0) }; }

        void AddApp(AppRule rule) { CloseSheet(); Send(new Request { Cmd = "add", App = rule }); }

        void BrowseExe()
        {
            var dialog = new OpenFileDialog { Filter = "Apps (*.exe)|*.exe", Title = "Choose an app" };
            if (dialog.ShowDialog(window) != true) return;
            var rule = Catalog.FromExe(null, dialog.FileName);
            string reason = rule.Targets.Select(Targets.Refuse).FirstOrDefault(r => r != null);
            if (reason != null) Tell("This app can't be added", reason); else AddApp(rule);
        }

        void OpenVpns()
        {
            OpenSheet("vpn", "Trusted VPNs", "Protected apps can only use the connections switched on here. If yours is missing, connect it first.");
            FillVpns();
        }

        void FillVpns()
        {
            var list = Get<StackPanel>("SheetList");
            list.Children.Clear();
            if (status == null) return;
            foreach (var t in status.Tunnels)
            {
                var tunnel = t;
                var toggle = new CheckBox { Style = (Style)window.Resources["Switch"], IsChecked = t.Trusted, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(toggle, "Trust " + t.Name);
                toggle.Click += delegate
                {
                    bool on = toggle.IsChecked == true;
                    if (!on) { Send(new Request { Cmd = "trust", Key = tunnel.Key, On = false }); return; }
                    toggle.IsChecked = false;
                    Confirm("Trust " + tunnel.Name + "?", "Only do this if you are sure it is a VPN. Protected apps will use it to reach the internet.",
                        "Trust", delegate { Send(new Request { Cmd = "trust", Key = tunnel.Key, On = true }); });
                };
                list.Children.Add(Row(t.Name, (t.Up ? "Connected" : "Not connected") + (t.Description == t.Name ? "" : " · " + t.Description), null, toggle));
            }
            if (list.Children.Count == 0) list.Children.Add(Note("No VPN connections found."));
        }

        void Confirm(string title, string text, string yes, Action action) { OpenAsk(title, text, yes, "Cancel", action); }
        void Tell(string title, string text) { Show(); OpenAsk(title, text, null, "OK", null); }

        void OpenAsk(string title, string text, string yes, string no, Action action)
        {
            onYes = action;
            Get<TextBlock>("AskTitle").Text = title;
            Get<TextBlock>("AskText").Text = text;
            Get<Button>("AskYes").Content = yes;
            Get<Button>("AskYes").Visibility = yes == null ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("AskNo").Content = no;
            Get<Button>("AskNo").Margin = new Thickness(yes == null ? 0 : 8, 0, 0, 0);
            Get<UIElement>("Ask").Visibility = Visibility.Visible;
            Get<Button>("AskNo").Focus();
        }

        void CloseAsk() { onYes = null; Get<UIElement>("Ask").Visibility = Visibility.Collapsed; }

        // ---- theme ---------------------------------------------------------------------------

        void Theme()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            Palette(v is int && (int)v == 0);
        }

        void Palette(bool dark)
        {
            string[] names = { "Bg", "Surface", "Ink", "Muted", "Line", "Track", "Accent", "OnAccent", "Danger" };
            string[] values = dark
                ? new[] { "#141A18", "#1E2623", "#E9EFEC", "#9DABA5", "#2C3632", "#4A5752", "#5CC4A5", "#0B2A21", "#C04A3D" }
                : new[] { "#F5F7F6", "#FFFFFF", "#17211D", "#5D6A65", "#DDE4E0", "#B4C0BB", "#0E6A54", "#FFFFFF", "#A8352A" };
            for (int i = 0; i < names.Length; i++) app.Resources[names[i]] = new BrushConverter().ConvertFromString(values[i]);
        }

#if DEMO
        // Renders one state to a PNG without touching the service. Not part of the release build.
        public void Demo(string state, string file, bool dark)
        {
            demo = true;
            Palette(dark);
            var apps = new List<AppRule>
            {
                new AppRule { Id = "1", Name = "ChatGPT", Icon = "shell:AppsFolder\\OpenAI.Codex_2p2nqsd0c76g0!App", Files = 31 },
                new AppRule { Id = "2", Name = "Google Chrome", Icon = @"C:\Program Files\Google\Chrome\Application\chrome.exe", Files = 9 },
                new AppRule { Id = "3", Name = "Claude", Icon = "shell:AppsFolder\\Claude_pzs8sxrjxfjjc!Claude", Files = 14 }
            };
            var s = new Status
            {
                Enabled = state != "off", Anthropic = true, VpnUp = state != "cut", Apps = state == "empty" ? new List<AppRule>() : apps,
                Tunnels = Tunnels.Scan(new Dictionary<string, bool>())
            };
            var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            int step = 0;
            wait.Tick += delegate
            {
                if (state == "drop" && step > 0)
                {
                    if (step == 1) { s.VpnUp = false; Render(s); }
                    else Capture(file.Replace(".png", "-" + (step - 1) + ".png"));
                    wait.Interval = TimeSpan.FromMilliseconds(step == 1 ? 60 : 170);
                    if (step++ < 6) return;
                    wait.Stop(); tray.Visible = false; app.Shutdown();
                    return;
                }
                if (step++ == 0)
                {
                    Render(state == "install" ? null : s);
                    if (state == "picker") { OpenPicker(); wait.Interval = TimeSpan.FromSeconds(12); }
                    if (state == "vpn") OpenVpns();
                    if (state == "ask") Confirm("Turn protection off?", "Until you turn it back on, every app can connect without the VPN and see your real IP address.", "Turn off", null);
                    return;
                }
                wait.Stop();
                Capture(file);
                tray.Visible = false;
                app.Shutdown();
            };
            wait.Start();
        }

        void Capture(string file)
        {
            var root = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth * 3 / 2, (int)root.ActualHeight * 3 / 2, 144, 144, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var box = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                dc.DrawRectangle(window.Background, null, box);
                dc.DrawRectangle(new VisualBrush(root), null, box);
            }
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) png.Save(f);
        }
#endif
    }
}
