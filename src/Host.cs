using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Penchant.Core;
using Penchant.Tablets;
using Penchant.Ui;
using Penchant.Update;
using Penchant.Windows;
using Forms = System.Windows.Forms;

namespace Penchant
{
    /// <summary>Ties the tablet, the engine, the taskbar icon and the windows together.</summary>
    class Host : IOutput
    {
        public const string Website = "https://github.com/" + Updater.Repository;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string[] Drivers = { "OpenTabletDriver", "Wacom_Tablet", "WTabletService", "PenTablet", "PentabletService", "HuionTablet", "GaomonTablet", "TabletDriver", "VeikkTablet", "VKTablet" };

        public readonly Engine Engine;
        public readonly TabletService Tablet = new TabletService();
        public readonly Updater Updater;
        public readonly bool HadSettings;
        public Notice Notice { get; private set; }

        /// <summary>Something the panel shows has changed. Raised on the UI thread.</summary>
        public event Action StateChanged;

        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly SettingsStore store;
        readonly bool preview;
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        readonly DispatcherTimer connectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        readonly DispatcherTimer watchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        readonly Timer penTimer;
        readonly MenuOverlay menu;
        readonly EdgeOverlay edge;
        readonly HintOverlay hint;

        Panel panel;
        Tutorial tutorial;
        Checkup checkup;
        Board board;
        Reader reader;
        GestureSetup gestureSetup;
        GameSetup gameSetup;
        EdgeTrainer edgeTrainer;
        readonly Scribe scribe;
        Process trainer;
        double panelClosed = -1, lastReport = -10, nextUpdateCheck = 30;
        bool? announced;
        int profileBeforeApp = -1;
        string warnedApp;
        bool warnedSignal, warnedDriver;
        int gaps;
        bool quitting;

        public double Now { get { return clock.Elapsed.TotalSeconds; } }

        /// <summary>preview: build the windows for screenshots without an icon, a tablet or saving anything.</summary>
        public Host(string folder, bool preview)
        {
            this.preview = preview;
            store = new SettingsStore(folder);
            Engine = new Engine(this, preview ? Settings.Default() : store.Load());
            HadSettings = store.FoundExisting;
            Updater = new Updater(Path.Combine(Path.GetTempPath(), "Penchant update"));
            Notice = new Notice();
            menu = new MenuOverlay();
            edge = new EdgeOverlay();
            hint = new HintOverlay();
            scribe = new Scribe(this);
            if (preview) { Tablet.Pretend(TabletModel.All.First(t => t.Name == "VEIKK VK430 V2")); return; }

            Engine.Requested += c => ui.BeginInvoke((Action)(() => Handle(c)));
            Tablet.Report += OnReport;
            Tablet.StateChanged += delegate
            {
                if (Tablet.State == TabletState.Connected) Engine.SetTablet(Tablet.Model); else Engine.ReleaseAll();
                ui.BeginInvoke((Action)OnTabletState);
            };
            Updater.Changed += () => ui.BeginInvoke((Action)Refresh);
            saveTimer.Tick += delegate { Save(); };
            connectionTimer.Tick += delegate { connectionTimer.Stop(); AnnounceConnection(); };
            watchTimer.Tick += delegate { Watch(); };
            penTimer = new Timer(delegate { Engine.Tick(Now); }, null, 20, 20);
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

            tray.MouseUp += OnTrayClick;
            Refresh();
            tray.Visible = true;
            watchTimer.Start();
            connectionTimer.Start();
            Tablet.Start();
            Save();
        }

        // ---- tablet ----

        void OnReport(TabletReport r)
        {
            double now = Now;
            if (r.OutOfRange) lastReport = -10;     // the tablet says so itself, so it isn't a signal problem
            else if (r.HasPen)
            {
                double gap = now - lastReport;
                if (gap > 0.055 && gap < 0.1) gaps++;
                lastReport = now;
            }
            Engine.Process(r, now);
        }

        void OnTabletState()
        {
            Refresh();
            // Wait a moment, so a wobbly plug doesn't set off a string of notices.
            connectionTimer.Stop();
            connectionTimer.Start();
        }

        void AnnounceConnection()
        {
            bool connected = Tablet.State == TabletState.Connected;
            bool first = announced == null, changed = announced != connected;
            announced = connected;
            if (first || !changed || !Engine.Settings.ConnectionNotice || tutorial != null) return;
            string name = Tablet.Model == null ? "Tablet" : Tablet.Model.Name;
            Notice.Say(connected ? "\uE73E" : "\uE711", name + (connected ? " connected" : " unplugged"));
        }

        // ---- things worth noticing ----

        void Watch()
        {
            var s = Engine.Settings;
            bool penInUse = Now - lastReport < 1.5;
            var app = Native.GetForegroundApp();
            if (app != null && app.Name != "Penchant")
            {
                FollowApp(app.Name);
                if (app.Elevated && penInUse && s.AdminWarning && warnedApp != app.Name && !IsElevated())
                {
                    warnedApp = app.Name;
                    Notice.Say("\uE7EF", app.Name + " runs as administrator, so Windows won't let the pen control it.", 4);
                }
                else if (!app.Elevated) warnedApp = null;
            }
            if (gaps > 25 && !warnedSignal && s.SignalWarning)
            {
                warnedSignal = true;
                Notice.Say("\uE7BA", "The tablet's signal keeps cutting out. Try another USB port.", 4);
            }
            if (gaps > 0) gaps--;
            if (!warnedDriver && s.DriverWarning && Tablet.State == TabletState.Connected && Now > 5)
            {
                warnedDriver = true;
                GC.Collect();   // reading the tablet list leaves a lot behind
                var others = OtherDrivers();
                if (others.Count > 0) Notice.Say("\uE7BA", others[0] + " is also running. Close it if the cursor jumps.", 4);
            }

            if (s.AutoUpdate && Now > nextUpdateCheck)
            {
                nextUpdateCheck = Now + 24 * 3600;
                Updater.Check();
            }
            if (s.AutoUpdate && Updater.Ready != null && Now - lastReport > 300 && panel == null && tutorial == null && gestureSetup == null && gameSetup == null && edgeTrainer == null && trainer == null && checkup == null && (board == null || !board.IsVisible) && (reader == null || !reader.IsVisible)) InstallUpdate();
        }

        void FollowApp(string app)
        {
            if (trainer != null) return;
            var s = Engine.Settings;
            int wanted = s.Profiles.FindIndex(p => p.Apps.Any(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)));
            if (wanted >= 0 && wanted != s.Active && profileBeforeApp < 0)
            {
                profileBeforeApp = s.Active;
                Switch(wanted);
            }
            else if (wanted < 0 && profileBeforeApp >= 0)
            {
                int back = profileBeforeApp;
                profileBeforeApp = -1;
                if (back < s.Profiles.Count && back != s.Active) Switch(back);
            }
        }

        static bool IsElevated()
        {
            using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
                return new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        public List<string> OtherDrivers()
        {
            return Process.GetProcesses().Select(p => p.ProcessName).Where(n => Drivers.Any(d => n.StartsWith(d, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        }

        /// <summary>Shown at the top of the panel until they are dealt with.</summary>
        public List<string> Issues()
        {
            var list = new List<string>();
            if (preview) return list;
            var drivers = OtherDrivers();
            if (drivers.Count > 0) list.Add(string.Join(" and ", drivers) + " is running too. Two tablet drivers at once can make the cursor jump.");
            if (warnedSignal) list.Add("The tablet's signal has been cutting out. Another USB port or cable may help.");
            return list;
        }

        // ---- settings ----

        public void SaveSoon() { saveTimer.Stop(); saveTimer.Start(); }

        public void Save()
        {
            saveTimer.Stop();
            if (preview) return;
            try { lock (Engine.Sync) store.Save(Engine.Settings); }
            catch (IOException) { SaveSoon(); }     // a backup tool may have it open
            catch (UnauthorizedAccessException) { Notice.Say("\uE783", "Couldn't save your settings.", 3); }
        }

        void Handle(Command command)
        {
            if (command == Command.OpenPanel) { ShowPanel(); return; }
            if (command == Command.Keyboard) { if (Engine.Settings.WriteKeyboard && (board == null || !board.IsVisible)) Engine.ToggleWriting(Now); else ToggleKeyboard(); return; }
            if (command == Command.ReadAloud) { ReadAloud(); return; }
            if (command == Command.TouchpadChanged)
            {
                Notice.Say("\uEFA5", Engine.Settings.Current.Touchpad ? "Touchpad mode on" : "Touchpad mode off. The pen moves the cursor in the air");
                SaveSoon();
            }
            if (command == Command.ProfileChanged) { profileBeforeApp = -1; AnnounceProfile(); SaveSoon(); }
            if (command == Command.PauseChanged) Notice.Say(Engine.Paused ? "\uE769" : "\uE768", Engine.Paused ? "Tablet paused" : "Tablet on");
            Refresh();
        }

        void AnnounceProfile() { Notice.Say("\uE70F", Engine.Settings.Current.Name, 1.2); }

        void Switch(int index)
        {
            Engine.ReleaseAll();
            lock (Engine.Sync) Engine.Settings.Active = index;
            AnnounceProfile();
            Refresh();
        }

        public void SelectProfile(int index)
        {
            if (index == Engine.Settings.Active) return;
            profileBeforeApp = -1;
            Change(delegate { Engine.Settings.Active = index; });
        }

        public void CopyProfile()
        {
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var copy = json.Deserialize<Profile>(json.Serialize(Engine.Settings.Current));
            copy.Name += " copy";
            copy.Apps.Clear();
            Change(delegate { Engine.Settings.Profiles.Add(copy); Engine.Settings.Active = Engine.Settings.Profiles.Count - 1; });
        }

        public void DeleteProfile()
        {
            if (Engine.Settings.Profiles.Count < 2) return;
            profileBeforeApp = -1;
            Change(delegate { Engine.Settings.Profiles.RemoveAt(Engine.Settings.Active); Engine.Settings.Active = 0; });
        }

        public void Reset() { Replace(Settings.Default()); }

        public void Replace(Settings settings)
        {
            Change(delegate { Engine.Settings = settings; });
            if (Tablet.Model != null) Engine.SetTablet(Tablet.Model);
        }

        void Change(Action change)
        {
            Engine.ReleaseAll();
            lock (Engine.Sync) change();
            Save();
            Refresh();
        }

        public bool StartWithWindows
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Penchant") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("Penchant", "\"" + Forms.Application.ExecutablePath + "\" --background");
                    else k.DeleteValue("Penchant", false);
                }
            }
        }

        public void ToggleTouchpad()
        {
            if (Engine.Settings.Current.Game) return;
            Change(delegate { Engine.Settings.Current.Touchpad = !Engine.Settings.Current.Touchpad; });
        }

        public void InstallUpdate() { Save(); Updater.Install(); }

        // ---- windows and icon ----

        public void ShowPanel()
        {
            if (panel == null)
            {
                panel = new Panel(this);
                panel.Closed += delegate { panel = null; panelClosed = Now; };
                panel.Show();
            }
            panel.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(panel).Handle);
        }

        public void ShowTutorial()
        {
            HideKeyboard();
            if (edgeTrainer != null) edgeTrainer.Close();
            if (gestureSetup != null) gestureSetup.Close();
            if (gameSetup != null) gameSetup.Close();
            if (tutorial == null) { tutorial = new Tutorial(this); tutorial.Show(); }
            tutorial.Activate();
        }

        public void TutorialClosed()
        {
            tutorial = null;
            if (quitting) return;       // an update closed it; show it again next time
            Engine.Settings.LastSeenVersion = Updater.Current.ToString();
            Save();
            Refresh();
        }

        // ---- experiments ----

        /// <summary>Whether the connected tablet has been through the gesture setup.</summary>
        public GestureFit GestureFit
        {
            get
            {
                GestureFit fit;
                return Tablet.Model != null && Engine.Settings.Fits.TryGetValue(Tablet.Model.Name, out fit) ? fit : null;
            }
        }

        public void SetGestures(bool on) { Change(delegate { Engine.Settings.Gestures = on; }); }

        public void ShowGestureSetup()
        {
            HideKeyboard();
            if (tutorial != null || gameSetup != null || edgeTrainer != null) return;
            if (gestureSetup == null)
            {
                gestureSetup = new GestureSetup(this);
                gestureSetup.Closed += delegate { gestureSetup = null; Refresh(); };
                gestureSetup.Show();
            }
            gestureSetup.Activate();
        }

        public void ShowEdgeTrainer()
        {
            HideKeyboard();
            if (tutorial != null || gameSetup != null || gestureSetup != null || checkup != null) return;
            if (edgeTrainer == null)
            {
                edgeTrainer = new EdgeTrainer(this);
                edgeTrainer.Closed += delegate { edgeTrainer = null; Refresh(); };
                edgeTrainer.Show();
            }
            edgeTrainer.Activate();
        }

        public Profile GameProfile { get { return Engine.Settings.Profiles.Find(p => p.Game); } }

        public void ShowGameSetup()
        {
            HideKeyboard();
            if (tutorial != null || gestureSetup != null || edgeTrainer != null) return;
            if (gameSetup == null)
            {
                gameSetup = new GameSetup(this);
                gameSetup.Closed += delegate { gameSetup = null; Refresh(); };
                gameSetup.Show();
            }
            gameSetup.Activate();
        }

        /// <summary>Its settings are kept, so it can come back without another setup.</summary>
        public void SetGameMode(Profile profile)
        {
            var s = Engine.Settings;
            profileBeforeApp = -1;
            Change(delegate
            {
                var now = s.Profiles.Find(p => p.Game);
                var active = s.Current;
                s.Profiles.RemoveAll(p => p.Game);
                if (profile == null) s.ParkedGame = now; else { s.Profiles.Add(profile); s.ParkedGame = null; }
                s.Active = Math.Max(0, s.Profiles.IndexOf(active));
            });
        }

        /// <summary>Opens the shooting range in a process of its own, with the pen in game mode until it closes.</summary>
        public void RunTrainer(bool find, Action<double> found)
        {
            if (trainer != null || GameProfile == null) return;
            var game = GameProfile;
            int before = Engine.Settings.Active;
            bool listening = Engine.ListenOnly;
            Engine.ReleaseAll();
            lock (Engine.Sync) { Engine.Settings.Active = Engine.Settings.Profiles.IndexOf(game); Engine.ListenOnly = false; }
            double degrees = GameInfo.Find(game.GameName).Yaw * game.GameSens;
            trainer = new Process { StartInfo = new ProcessStartInfo(Forms.Application.ExecutablePath, "--trainer " + degrees.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + (find ? " --find" : "")) { UseShellExecute = false }, EnableRaisingEvents = true };
            trainer.Exited += delegate
            {
                int code = trainer.ExitCode;
                ui.BeginInvoke((Action)delegate
                {
                    trainer = null;
                    Engine.ReleaseAll();
                    lock (Engine.Sync) { Engine.Settings.Active = Math.Min(before, Engine.Settings.Profiles.Count - 1); Engine.ListenOnly = listening && (gameSetup != null || tutorial != null || gestureSetup != null || checkup != null); }
                    Refresh();
                    if (found != null && code > 100 && code < 5000) found(code / 1000.0);
                });
            };
            trainer.Start();
        }

        // ---- keyboard and voice ----

        public void ToggleKeyboard()
        {
            if (board == null) board = new Board(this);
            if (board.IsVisible) board.Dismiss(); else board.Open();
        }

        public void HideKeyboard() { if (board != null && board.IsVisible) board.Dismiss(); }

        /// <summary>Windows' own voice typing, which writes into whatever has focus.</summary>
        public void Dictate() { InputSender.Keys("Win+H", true); InputSender.Keys("Win+H", false); }

        /// <summary>Copies the selection to find out what it is, then puts the clipboard back.</summary>
        public void ReadAloud()
        {
            if (reader == null) reader = new Reader(this);
            if (reader.IsVisible) { reader.Stop(); return; }
            var before = SaveClipboard();
            uint number = Native.GetClipboardSequenceNumber();
            InputSender.Keys("Ctrl+C", true);
            InputSender.Keys("Ctrl+C", false);
            int tries = 0;
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            wait.Tick += delegate
            {
                bool copied = Native.GetClipboardSequenceNumber() != number;
                if (!copied && ++tries < 10) return;
                wait.Stop();
                string text = "";
                try
                {
                    if (copied && Clipboard.ContainsText()) text = Clipboard.GetText();
                    if (copied && before != null) Clipboard.SetDataObject(before, true);
                }
                catch (System.Runtime.InteropServices.ExternalException) { }    // another program has the clipboard open
                if (text.Trim().Length > 0) reader.Read(text); else Notice.Say("\uE767", "Select some text first.", 3);
            };
            wait.Start();
        }

        string[] voices;
        public string[] Voices { get { return voices ?? (voices = Reader.Voices()); } }

        public bool IsReading { get { return reader != null && reader.IsVisible; } }

        public void TryVoice()
        {
            if (reader == null) reader = new Reader(this);
            reader.Read("Hello. This is how I sound when I read your text aloud.");
        }

        static DataObject SaveClipboard()
        {
            try
            {
                var kept = new DataObject();
                if (Clipboard.ContainsText()) kept.SetText(Clipboard.GetText());
                else if (Clipboard.ContainsImage()) kept.SetImage(Clipboard.GetImage());
                else if (Clipboard.ContainsFileDropList()) kept.SetFileDropList(Clipboard.GetFileDropList());
                else return null;
                return kept;
            }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
        }

        public void ShowCheckup()
        {
            if (checkup != null) checkup.Close();
            checkup = new Checkup(this);
            checkup.Closed += delegate(object s, EventArgs e) { if (checkup == s) checkup = null; };
            checkup.Show();
            checkup.Activate();
        }

        void OnTrayClick(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                if (panel != null) panel.FadeAway();
                else if (Now - panelClosed > 0.3) ShowPanel();     // clicking the icon also takes focus away from an open panel
            }
            if (e.Button == Forms.MouseButtons.Right) ShowTrayMenu();
        }

        void ShowTrayMenu()
        {
            var m = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, FontSize = 14 };
            Add(m, "Open Penchant", false, ShowPanel);
            Add(m, "Pause tablet", Engine.Paused, Engine.TogglePause);
            if (!Engine.Settings.Current.Absolute && !Engine.Settings.Current.Game) Add(m, "Touchpad mode", Engine.Settings.Current.Touchpad, ToggleTouchpad);
            if (GameProfile != null) Add(m, "Aim trainer", false, () => RunTrainer(false, null));
            Add(m, "Keyboard", board != null && board.IsVisible, ToggleKeyboard);
            m.Items.Add(Line());
            for (int i = 0; i < Engine.Settings.Profiles.Count; i++) { int index = i; Add(m, Engine.Settings.Profiles[i].Name, i == Engine.Settings.Active, () => SelectProfile(index)); }
            m.Items.Add(Line());
            Add(m, "Quit", false, Quit);
            m.IsOpen = true;
            var source = (HwndSource)PresentationSource.FromVisual(m);
            if (source != null) Native.SetForegroundWindow(source.Handle);     // so clicking elsewhere closes it
        }

        static void Add(System.Windows.Controls.ContextMenu m, string text, bool on, Action click)
        {
            var item = new System.Windows.Controls.MenuItem { Header = text, IsChecked = on };
            item.Click += delegate { click(); };
            m.Items.Add(item);
        }

        static FrameworkElement Line()
        {
            var line = new System.Windows.Shapes.Rectangle { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
            line.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Stroke");
            return line;
        }

        void Refresh()
        {
            if (quitting) return;
            bool on = Tablet.State == TabletState.Connected && !Engine.Paused;
            var old = tray.Icon;
            tray.Icon = DrawIcon(Native.GetSystemMetrics(49), Theme.Dark ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(27, 27, 27), on ? 1 : 0.45);
            if (old != null) { Native.DestroyIcon(old.Handle); old.Dispose(); }
            string text = Tablet.State == TabletState.Connected ? Tablet.Model.Name + ": " + (Engine.Paused ? "paused" : Engine.Settings.Current.Name) : "Penchant: no tablet connected";
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            if (StateChanged != null) StateChanged();
        }

        /// <summary>A pen nib, drawn at whatever size the taskbar asks for.</summary>
        public static Icon DrawIcon(int size, System.Drawing.Color color, double opacity)
        {
            using (var bitmap = DrawNib(size, System.Drawing.Color.FromArgb((int)(255 * opacity), color))) return Icon.FromHandle(bitmap.GetHicon());
        }

        public static Bitmap DrawNib(int size, System.Drawing.Color color)
        {
            var bitmap = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = new SolidBrush(color))
            using (var nib = new GraphicsPath(FillMode.Alternate))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 16f, size / 16f);
                g.TranslateTransform(8, 8);
                g.RotateTransform(45);
                g.TranslateTransform(-8, -8);
                nib.AddPolygon(new[] { new PointF(5.4f, -0.6f), new PointF(10.6f, -0.6f), new PointF(10.6f, 1.6f), new PointF(5.4f, 1.6f) });
                nib.StartFigure();
                nib.AddBezier(5.4f, 2.8f, 4.6f, 5.5f, 4.0f, 7.5f, 3.9f, 8.6f);
                nib.AddBezier(3.9f, 8.6f, 5.6f, 11.2f, 6.9f, 13.6f, 8f, 16.6f);
                nib.AddBezier(8f, 16.6f, 9.1f, 13.6f, 10.4f, 11.2f, 12.1f, 8.6f);
                nib.AddBezier(12.1f, 8.6f, 12.0f, 7.5f, 11.4f, 5.5f, 10.6f, 2.8f);
                nib.CloseFigure();
                nib.AddEllipse(6.7f, 6.6f, 2.6f, 2.6f);
                nib.AddPolygon(new[] { new PointF(7.65f, 9.0f), new PointF(8.35f, 9.0f), new PointF(8.2f, 14.2f), new PointF(7.8f, 14.2f) });
                g.FillPath(brush, nib);
            }
            return bitmap;
        }

        public static ImageSource WindowIcon()
        {
            using (var icon = Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location))
                return Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }

        void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
            ui.BeginInvoke((Action)delegate { Theme.Apply(Application.Current.Resources); Refresh(); });
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            HideKeyboard();
            if (reader != null) reader.Stop();
            watchTimer.Stop();
            connectionTimer.Stop();
            Engine.ReleaseAll();
            Save();
            tray.Visible = false;
            tray.Dispose();
            Application.Current.Shutdown();
        }

        // ---- IOutput ----

        void IOutput.Move(int x, int y) { InputSender.Move(x, y); }
        void IOutput.Button(string button, bool down) { InputSender.Button(button, down); }
        void IOutput.Wheel(int delta) { InputSender.Wheel(delta); }
        void IOutput.Keys(string shortcut, bool down) { InputSender.Keys(shortcut, down); }

        void IOutput.GetCursor(out int x, out int y)
        {
            Native.Point p;
            Native.GetCursorPos(out p);
            x = p.X; y = p.Y;
        }

        void IOutput.Open(string path)
        {
            ui.BeginInvoke((Action)delegate
            {
                try { Process.Start(path); }
                catch (Exception ex)
                {
                    if (!(ex is System.ComponentModel.Win32Exception || ex is FileNotFoundException)) throw;
                    Notice.Say("\uE783", "Couldn't open " + Path.GetFileName(path) + ".", 3);
                }
            });
        }

        ScreenArea IOutput.Screen(int monitor)
        {
            if (monitor < 0) return new ScreenArea(Native.GetSystemMetrics(76), Native.GetSystemMetrics(77), Native.GetSystemMetrics(78), Native.GetSystemMetrics(79));
            var all = Forms.Screen.AllScreens;
            var b = (monitor == 0 || monitor > all.Length ? Forms.Screen.PrimaryScreen : all[monitor - 1]).Bounds;
            return new ScreenArea(b.X, b.Y, b.Width, b.Height);
        }

        void IOutput.ShowMenu(int x, int y, int selected) { var entries = Engine.MenuEntries; ui.BeginInvoke((Action)(() => menu.Present(x, y, entries, Engine.Settings.MenuSize, selected))); }
        void IOutput.Turn(int x, int y) { InputSender.Turn(x, y); }
        void IOutput.WheelSide(int delta) { InputSender.WheelSide(delta); }
        bool IOutput.CursorShown() { return Native.CursorShown(); }
        void IOutput.ShowHint(string text)
        {
            Native.Point p;
            Native.GetCursorPos(out p);
            ui.BeginInvoke((Action)(() => hint.Present(p.X, p.Y, text)));
        }
        void IOutput.Beep(Edges side) { Beeper.Play((side & (Edges.Left | Edges.Right)) != 0 ? 880 : 660, (int)Engine.Settings.BeepVolume); }
        void IOutput.HideMenu() { ui.BeginInvoke((Action)(() => menu.Hide())); }
        void IOutput.ShowEdges(int x, int y, Edges edges) { ui.BeginInvoke((Action)(() => edge.Present(x, y, edges, Engine.Settings.HintSize))); }
    }
}
