using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Penchant.Core;
using Penchant.Tablets;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>The panel that opens above the taskbar. A home page, and pages behind it.</summary>
    class Panel : Window
    {
        const double PanelWidth = 380, PanelHeight = 620, Gap = 12;

        readonly Host host;
        readonly DockPanel frame = new DockPanel();
        readonly ContentControl header = new ContentControl();
        readonly ScrollViewer body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly Stack<Action> trail = new Stack<Action>();
        readonly Dictionary<int, Border> buttonRows = new Dictionary<int, Border>();
        Action current;
        bool closing, dialogOpen;
        PenView penView;

        Settings S { get { return host.Engine.Settings; } }
        Profile P { get { return S.Current; } }

        public Panel(Host host)
        {
            this.host = host;
            Title = "Penchant";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = PanelWidth;
            Height = PanelHeight;
            FontSize = 14;
            SetResourceReference(FontFamilyProperty, "Text");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(8) });

            DockPanel.SetDock(header, Dock.Top);
            header.Margin = new Thickness(12, 10, 12, 4);
            body.Padding = new Thickness(12, 0, 12, 12);
            frame.Children.Add(header);
            frame.Children.Add(body);
            Content = frame;

            host.StateChanged += Refresh;
            host.Engine.InputChanged += OnInput;
            Closed += delegate { if (penView != null) penView.Stop(); host.StateChanged -= Refresh; host.Engine.InputChanged -= OnInput; };
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                if (trail.Count > 0) Back(); else FadeAway();
            };
            Go(Home, false);
        }

        // ---- window ----

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
            Native.SetDark(handle, Theme.Dark);
            Native.RoundCorners(handle);
            bool acrylic = Native.SetBackdrop(handle, 3);
            Background = Brushes.Transparent;
            frame.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, acrylic ? "BackClear" : "Back");
            Place();
        }

        void Place()
        {
            var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            var area = screen.WorkingArea;
            double scale = Native.ScaleAt(area.Left + area.Width / 2, area.Top + area.Height / 2);
            int w = (int)(PanelWidth * scale), h = Math.Min((int)(PanelHeight * scale), area.Height - (int)(2 * Gap * scale)), gap = (int)(Gap * scale);
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), area.Right - w - gap, area.Bottom - h - gap, w, h, 0x0010);
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            Place();
            var slide = new TranslateTransform();
            frame.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            if (!dialogOpen) FadeAway();
        }

        public void FadeAway()
        {
            if (closing) return;
            closing = true;
            host.Save();
            Dispatcher.BeginInvoke((Action)Close);
        }

        // ---- navigation ----

        void Go(Action page, bool remember = true)
        {
            bool deeper = remember && current != null, moved = deeper || current == null && IsLoaded;
            if (deeper) trail.Push(current);
            current = page;
            buttonRows.Clear();
            page();
            body.ScrollToTop();
            if (moved) SlideIn(deeper ? 24 : -24);
        }

        /// <summary>Going in comes from the right, going back from the left.</summary>
        void SlideIn(double from)
        {
            var page = body.Content as UIElement;
            if (page == null || !IsLoaded || !SystemParameters.ClientAreaAnimation) return;
            var time = TimeSpan.FromMilliseconds(160);
            var move = new TranslateTransform();
            page.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
        }

        void Back() { var page = trail.Pop(); current = null; Go(page, false); }

        void Refresh() { double at = body.VerticalOffset; buttonRows.Clear(); current(); body.ScrollToVerticalOffset(at); }

        void Page(string title, params UIElement[] children)
        {
            var row = new DockPanel { Height = 36 };
            if (trail.Count > 0)
            {
                var back = new Button { Style = Kit.Find("Quiet"), Content = Kit.Icon("\uE72B", 13), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                back.Click += delegate { Back(); };
                System.Windows.Automation.AutomationProperties.SetName(back, "Back");
                row.Children.Add(back);
            }
            var text = Kit.Text(title, 16, "Fg", true);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            header.Content = row;
            body.Content = Kit.Stack(children);
        }

        void Changed() { host.SaveSoon(); }

        // ---- pages ----

        void Home()
        {
            var children = new List<UIElement> { TabletCard() };
            foreach (var issue in host.Issues()) children.Add(IssueCard(issue));
            children.Add(Kit.Choice("Profile", null, S.Profiles.Select(p => (object)p.Name).ToArray(), S.Active, i => { if (i >= 0) host.SelectProfile(i); }));
            if (!P.Absolute && !P.Game) children.Add(Kit.Switch("Touchpad mode", P.Touchpad ? P.TapClick ? "Touch to move, tap to click, lift to rest" : "Touch to move, lift to rest, pen buttons click" : "Off: the pen moves the cursor in the air", P.Touchpad, v => { host.ToggleTouchpad(); }));
            if (P.Absolute) children.Add(Kit.Slide("Tablet area", "Smaller means less hand movement", 5, 100, 1, "0'%'", P.Area, v => { P.Area = v; Changed(); }));
            else if (P.Game) children.Add(TurnSlider());
            else children.Add(Kit.Slide("Speed", null, 2, 200, 1, "0", P.Speed, v => { P.Speed = v; Changed(); }));
            children.Add(Kit.Slide("Smoothing", null, 0, 100, 1, "0", P.Smoothing, v => { P.Smoothing = v; Changed(); }));
            children.Add(Kit.Link("\uE7C9", "Pointer", P.Game ? "Sensitivity, squeeze to shoot" : "Clicks, scrolling, tablet area", () => Go(Pointer)));
            children.Add(Kit.Link("\uE765", "Buttons", "What the pen and tablet buttons do", () => Go(Buttons)));
            children.Add(Kit.Link("\uEA3A", "Circle menu", string.Join(", ", S.Menu.Take(3).Select(m => m.Label)) + "...", () => Go(CircleMenu)));
            children.Add(Kit.Link("\uE92E", "Keyboard and voice", "Type or write with the pen, read aloud", () => Go(KeyboardPage)));
            children.Add(Kit.Link("\uE945", "Experiments", "Pen gestures, game mode, aim trainer", () => Go(Experiments)));
            children.Add(Kit.Link("\uE716", "Profiles", "Rename, copy, switch by app", () => Go(Profiles)));
            children.Add(Kit.Link("\uE7BA", "Hints and notices", null, () => Go(Hints)));
            children.Add(Kit.Link("\uE713", "General", "Start-up, updates, backup", () => Go(General)));
            Page("Penchant", children.ToArray());
        }

        UIElement TabletCard()
        {
            bool ok = host.Tablet.State == TabletState.Connected;
            string title = ok ? host.Tablet.Model.Name : host.Tablet.State == TabletState.Unrecognised ? "Unknown tablet" : host.Tablet.State == TabletState.Busy ? host.Tablet.Model.Name : "No tablet connected";
            string detail = host.Engine.Paused ? "Paused" : ok ? "Connected" : host.Tablet.State == TabletState.Unrecognised ? "This one isn't supported yet" : host.Tablet.State == TabletState.Busy ? "Another program is using it" : "Plug it in and it will show up here";
            var pause = new CheckBox { IsChecked = !host.Engine.Paused, Style = Kit.Find("Switch"), ToolTip = "Turn the tablet on or off" };
            System.Windows.Automation.AutomationProperties.SetName(pause, "Tablet on");
            pause.Click += delegate { host.Engine.TogglePause(); };
            var row = Kit.Row(title, detail, pause, "\uE70F");
            if (penView != null) penView.Stop();
            penView = ok ? new PenView(host) : null;
            var card = Kit.Card(row, penView);
            if (host.Tablet.State == TabletState.Unrecognised)
                card.Child = Kit.Stack(row, Kit.Buttons(Kit.Button("Copy details", () => Copy(host.Tablet.Details)), Kit.Button("Ask for support", () => Open(Host.Website + "/issues/new?template=tablet.yml"))));
            return card;
        }

        static UIElement IssueCard(string text)
        {
            var icon = Kit.Icon("\uE7BA", 14);
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Caution");
            icon.Margin = new Thickness(2, 0, 14, 0);
            var row = new DockPanel();
            row.Children.Add(icon);
            row.Children.Add(Kit.Text(text, 13));
            return Kit.Card(row);
        }

        internal PenView Live { get { return penView; } }

        internal void Pretend() { if (penView != null) penView.Pretend(); }

        UIElement TurnSlider() { return Kit.Slide("Full turn", "Pen travel to turn all the way round. Less is faster", 3, 60, 0.1, "0.0 cm", P.GameTurn, v => { P.GameTurn = v; Changed(); }); }

        void GamePage()
        {
            var names = GameInfo.All.Select(g => (object)g.Name).ToArray();
            var sens = new TextBox { Text = P.GameSens.ToString(), Width = 90 };
            sens.TextChanged += delegate { double v; if (double.TryParse(sens.Text, out v) && v > 0) { P.GameSens = v; Changed(); } };
            Page("Game mode",
                Kit.Choice("Game", null, names, Array.IndexOf(names, P.GameName), i => { P.GameName = (string)names[i]; P.GameSens = GameInfo.All[i].Usual; Changed(); Refresh(); }),
                Kit.Card(Kit.Row("Sensitivity in the game", "Must match the game's own setting", sens)),
                TurnSlider(),
                Kit.Slide("While zoomed in", "Speed while the right button is held", 20, 150, 5, "0'%'", P.GameAim, v => { P.GameAim = v; Changed(); }),
                Kit.Slide("Squeeze to shoot", "Pressure that fires. 0 turns it off", 0, 100, 1, "0'%'", P.GameSqueeze, v => { P.GameSqueeze = v; Changed(); }),
                Kit.Slide("Smoothing", "Removes shake, adds a little delay", 0, 60, 1, "0", P.Smoothing, v => { P.Smoothing = v; Changed(); }),
                Kit.Switch("Touchpad in menus", "Whenever the game shows a cursor. Turn it off if aiming doesn't work", P.GameMenus, v => { P.GameMenus = v; Changed(); }),
                Kit.Switch("Keep turning at the edge", "Your view carries on while the pen rests at the left or right edge", P.GameEdge, v => { P.GameEdge = v; Changed(); }),
                Kit.Buttons(Kit.Button("Aim trainer", () => Launch(false)), Kit.Button("Find my speed", () => Launch(true))));
        }

        void Launch(bool find)
        {
            var game = host.GameProfile;
            host.RunTrainer(find, gain => { game.GameTurn = Math.Round(Math.Max(3, game.GameTurn / gain), 1); host.Save(); host.Notice.Say("\uE7FC", "Full turn is now " + game.GameTurn.ToString("0.0") + " cm", 3); });
            FadeAway();
        }

        void Experiments()
        {
            var fit = host.GestureFit;
            bool gestures = S.Gestures && fit != null;
            var game = host.GameProfile;
            var list = new List<UIElement> {
                Kit.Note("New things that work, but may still change."),
                Kit.Heading("Pen gestures"),
                Kit.Switch("Pen gestures", gestures ? "On for this tablet" : fit != null ? "Off" : "Right click, zoom and more, without buttons. Starts with a one-minute setup", gestures, v =>
                {
                    if (v && fit == null) { host.ShowGestureSetup(); FadeAway(); }
                    else host.SetGestures(v);
                }) };
            if (gestures)
            {
                list.Add(Kit.Note("They work in touchpad mode."));
                if (!P.TapClick) list.Add(Kit.Note("Tapping hard and holding to right-click are off, because only the pen buttons click. \"Tap to click\" under Pointer brings them back."));
                if (P.TapClick && fit.Hard > 0)
                {
                    list.Add(Kit.Switch("Tap hard to right-click", null, S.HardRight, v => { S.HardRight = v; Changed(); }));
                    list.Add(Kit.Switch("Press hard to grab", "Press harder while touching, lift to let go", S.HardGrab, v => { S.HardGrab = v; Changed(); }));
                    list.Add(Kit.Slide("Hard means", null, 10, 100, 1, "0'%'", fit.Hard, v => { fit.Hard = v; Changed(); }));
                }
                if (P.TapClick) list.Add(Kit.Switch("Touch and hold to right-click", null, S.HoldRight, v => { S.HoldRight = v; Changed(); }));
                list.Add(Kit.Switch("Zoom along the left edge", null, S.ZoomEdge, v => { S.ZoomEdge = v; Changed(); }));
                list.Add(Kit.Switch("Scroll sideways along the top edge", null, S.SideEdge, v => { S.SideEdge = v; Changed(); }));
                list.Add(Kit.Switch("Volume along the bottom edge", null, S.VolumeEdge, v => { S.VolumeEdge = v; Changed(); }));
                list.Add(Kit.Switch("Scrolling glides to a stop", null, S.Coast, v => { S.Coast = v; Changed(); }));
                foreach (var corner in new[] { new[] { "topleft", "Tap the top left corner" }, new[] { "topright", "Tap the top right corner" }, new[] { "bottomleft", "Tap the bottom left corner" }, new[] { "bottomright", "Tap the bottom right corner" } })
                {
                    string key = corner[0];
                    var choices = new object[] { "Nothing special", Actions.RightClick, Actions.MiddleClick, Actions.Back, Actions.Forward, Actions.Keyboard, Actions.Modes, Actions.ReadAloud, Actions.OpenPanel };
                    Binding b;
                    list.Add(Kit.Choice(corner[1], null, choices, S.Corners.TryGetValue(key, out b) ? Math.Max(0, Array.IndexOf(choices, b.Action)) : 0, i =>
                    {
                        lock (host.Engine.Sync) { if (i == 0) S.Corners.Remove(key); else S.Corners[key] = new Binding((string)choices[i]); }
                        Changed();
                    }));
                }
                list.Add(Kit.Buttons(Kit.Button("Set up again", () => { host.ShowGestureSetup(); FadeAway(); })));
            }
            list.Add(Kit.Heading("Game mode"));
            list.Add(Kit.Switch("Game mode", game != null ? "Ready. Switch to it under Modes, or let it start with your game" : S.ParkedGame != null ? "Off. Your settings are kept" : "Aim in 3D games with the pen. Starts with a short setup", game != null, v =>
            {
                if (!v) host.SetGameMode(null);
                else if (S.ParkedGame != null) host.SetGameMode(S.ParkedGame);
                else { host.ShowGameSetup(); FadeAway(); }
            }));
            if (game != null)
            {
                list.Add(Kit.Buttons(Kit.Button("Aim trainer", () => Launch(false), true), Kit.Button("Set up again", () => { host.ShowGameSetup(); FadeAway(); })));
                list.Add(Kit.Note("Some competitive games ignore or don't allow input from tablet software. Check your game's rules first."));
            }
            Page("Experiments", list.ToArray());
        }

        void Pointer()
        {
            if (P.Game) { GamePage(); return; }
            var screens = new List<object> { "All", "Main" };
            for (int i = 1; i <= System.Windows.Forms.Screen.AllScreens.Length; i++) screens.Add("Monitor " + i);
            bool touchpad = P.Touchpad && !P.Absolute;
            Page("Pointer",
                Kit.Choice("Movement", P.Absolute ? "A spot on the tablet is a spot on the screen" : touchpad ? "Touch to move, lift to stop" : "Moves while the pen hovers", new object[] { "Touchpad", "Hover", "Tablet" }, P.Absolute ? 2 : touchpad ? 0 : 1,
                    i => { host.Engine.ReleaseAll(); P.Absolute = i == 2; if (i < 2) P.Touchpad = i == 0; Changed(); Refresh(); }),
                P.Absolute ? null : Kit.Slide("Speed", "Screen pixels for each millimetre", 2, 200, 1, "0", P.Speed, v => { P.Speed = v; Changed(); }),
                P.Absolute ? null : Kit.Slide("Acceleration", "Fast strokes travel further", 0, 100, 1, "0", P.Acceleration, v => { P.Acceleration = v; Changed(); }),
                P.Absolute ? Kit.Slide("Tablet area", "How much of the tablet covers the screen", 5, 100, 1, "0'%'", P.Area, v => { P.Area = v; Changed(); }) : null,
                P.Absolute ? Kit.Choice("Screen", null, screens.ToArray(), Math.Min(P.Monitor + 1, screens.Count - 1), i => { P.Monitor = i - 1; Changed(); }) : null,
                P.Absolute ? Kit.Switch("Match the screen's shape", "A circle you draw stays a circle", P.KeepShape, v => { P.KeepShape = v; Changed(); }) : null,
                Kit.Slide("Smoothing", "Removes shake. High values make the cursor trail behind", 0, 100, 1, "0", P.Smoothing, v => { P.Smoothing = v; Changed(); }),
                Kit.Heading("Clicking"),
                touchpad ? Kit.Switch("Tap to click", "Off: only the pen buttons click, so moving around never does", P.TapClick, v => { host.Engine.ReleaseAll(); P.TapClick = v; Changed(); Refresh(); }) : null,
                touchpad ? Kit.Switch("Scroll with pen button 2", "Hold it and slide to scroll. A short press still right-clicks", P.ButtonScroll, v => { host.Engine.ReleaseAll(); P.ButtonScroll = v; Changed(); }) : null,
                touchpad ? Kit.Note(P.TapClick ? "Tap twice to double-click. To drag, tap, touch again right away and slide, or hold pen button 1 while sliding." : "Pen button 1 clicks, twice for a double-click. Hold it and slide to drag. You can lift the pen and carry on while you hold it.") : null,
                touchpad && P.TapClick ? Kit.Slide("Tap-and-drag time", "How soon to touch again to start a drag", 0.1, 0.5, 0.02, "0.00 s", P.TapDrag, v => { P.TapDrag = v; Changed(); }) : null,
                touchpad ? Kit.Switch("Keep dragging at the edge", "The cursor carries on when the tablet runs out", P.EdgeGlide, v => { P.EdgeGlide = v; Changed(); }) : null,
                touchpad && P.TapClick ? Kit.Slide("Tap forgiveness", "Raise it if taps get missed, lower it if short slides click", 40, 200, 5, "0'%'", P.TapForgive, v => { P.TapForgive = v; Changed(); }) : null,
                touchpad ? null : Kit.Slide("Tap pressure", "How hard a tap has to be", 1, 60, 1, "0'%'", P.TipPressure, v => { P.TipPressure = v; Changed(); }),
                touchpad ? null : Kit.Slide("Click steadiness", "How far the pen can slip before a click becomes a drag", 0, 3, 0.1, "0.0 mm", P.Steadiness, v => { P.Steadiness = v; Changed(); }),
                Kit.Heading("Scrolling"),
                touchpad ? Kit.Switch("Scroll along the right edge", "Touch the edge and slide up or down", P.EdgeScroll, v => { P.EdgeScroll = v; Changed(); }) : null,
                Kit.Slide("Scroll speed", null, 5, 150, 1, "0", P.ScrollSpeed, v => { P.ScrollSpeed = v; Changed(); }),
                Kit.Switch("Reverse scrolling", "The page follows the pen, like on a phone", P.InvertScroll, v => { P.InvertScroll = v; Changed(); }),
                Kit.Heading("Tablet"),
                Kit.Choice("Rotation", "180° suits most left-handers", new object[] { "None", "90°", "180°", "270°" }, P.Rotation / 90, i => { P.Rotation = i * 90; Changed(); }));
        }

        List<int> AvailableInputs()
        {
            var model = host.Tablet.Model ?? TabletModel.Unknown;
            var list = new List<int> { Inputs.Tip };
            for (int i = 0; i < Math.Min(3, model.PenButtons); i++) list.Add(Inputs.Pen1 + i);
            for (int i = 0; i < Math.Min(Inputs.MaxButtons, model.Buttons); i++) list.Add(Inputs.Button1 + i);
            if (model.Wheels > 0) { list.Add(Inputs.WheelUp); list.Add(Inputs.WheelDown); }
            return list;
        }

        static string Summary(Binding b) { return b.Action == Actions.Shortcut || b.Action == Actions.OpenFile ? (string.IsNullOrEmpty(b.Value) ? b.Action + " (not set)" : System.IO.Path.GetFileName(b.Value)) : b.Action; }

        void Buttons()
        {
            var children = new List<UIElement> { Kit.Note("Press a button on your pen or tablet to see which one it is.") };
            foreach (int input in AvailableInputs())
            {
                int i = input;
                var row = Kit.Link(null, Inputs.Name(i), Summary(P.Get(i, false)) + (P.Double.ContainsKey(Inputs.Key(i)) ? ".  Twice: " + Summary(P.Double[Inputs.Key(i)]) : ""), () => Go(() => EditButton(i)));
                buttonRows[i] = row;
                children.Add(row);
            }
            children.Add(Kit.Slide("Double-press time", "How quickly the second press has to follow", 0.2, 0.8, 0.05, "0.00 s", S.DoublePress, v => { S.DoublePress = v; Changed(); }));
            Page("Buttons", children.ToArray());
        }

        void OnInput(int input, bool down)
        {
            Dispatcher.BeginInvoke((Action)delegate
            {
                Border row;
                if (buttonRows.TryGetValue(input, out row)) row.SetResourceReference(Border.BorderBrushProperty, down ? "Accent" : "Stroke");
            });
        }

        void EditButton(int input)
        {
            string key = Inputs.Key(input);
            var layerNames = new object[] { "Same as normal" }.Concat(Actions.All).ToArray();
            var twiceNames = new object[] { "Nothing special" }.Concat(Actions.All.Skip(1)).ToArray();
            bool wheel = input >= Inputs.WheelUp, tip = input == Inputs.Tip;
            Page(Inputs.Name(input),
                ActionCard("Does this", Actions.All, P.Normal, key),
                wheel || tip ? null : ActionCard("Pressed twice quickly", twiceNames, P.Double, key),
                ActionCard("With Tablet Control held", layerNames, P.Layer, key),
                Kit.Note("\"Tablet Control\" is a Ctrl key just for the tablet: hold the button that has it, and every other button does its second job."));
        }

        UIElement ActionCard(string title, object[] choices, Dictionary<string, Binding> bindings, string key)
        {
            Binding b;
            bool set = bindings.TryGetValue(key, out b);
            int selected = Array.IndexOf(choices, set ? b.Action : choices[0]);
            var combo = Kit.Combo(choices, selected, i =>
            {
                host.Engine.ReleaseAll();
                if (i == 0 && !Actions.All.Contains((string)choices[0])) bindings.Remove(key);
                else bindings[key] = new Binding((string)choices[i]);
                Changed();
                Refresh();
            });
            var label = Kit.Text(title, 13);
            label.Margin = new Thickness(0, 0, 0, 6);
            UIElement extra = null;
            if (set && b.Action == Actions.Shortcut) extra = Kit.Shortcut(b.Value, v => { b.Value = v; Changed(); });
            if (set && b.Action == Actions.OpenFile)
                extra = Kit.Buttons(Kit.Button(string.IsNullOrEmpty(b.Value) ? "Choose a file" : System.IO.Path.GetFileName(b.Value), delegate
                {
                    var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose what to open" };
                    if (ShowDialog(() => d.ShowDialog(this) == true)) { b.Value = d.FileName; Changed(); Refresh(); }
                }));
            return Kit.Card(label, combo, extra);
        }

        void CircleMenu()
        {
            var children = new List<UIElement> {
                Kit.Note("Hold the button that has \"Circle menu\", move the pen toward a choice and let go. Or click it, move, and tap. \"Modes\" opens a second ring with your profiles and touchpad mode."),
                Kit.Slide("Size", null, 70, 160, 5, "0'%'", S.MenuSize, v => { S.MenuSize = v; Changed(); }),
                Kit.Choice("Choices", null, new object[] { 4, 6, 8, 10 }, Array.IndexOf(new[] { 4, 6, 8, 10 }, S.Menu.Count), i => { ResizeMenu(4 + i * 2); Refresh(); }) };
            for (int i = 0; i < S.Menu.Count; i++)
            {
                var entry = S.Menu[i];
                var name = new TextBox { Text = entry.Label };
                name.TextChanged += delegate { entry.Label = name.Text; Changed(); };
                var where = Kit.Text(Direction(i, S.Menu.Count), 12, "FgDim");
                where.Margin = new Thickness(0, 0, 0, 4);
                var does = Kit.Combo(Actions.ForMenu, Array.IndexOf(Actions.ForMenu, entry.Action), a =>
                {
                    if (entry.Label == "" || entry.Label == "Empty" || Actions.ForMenu.Contains(entry.Label)) entry.Label = Actions.ForMenu[a];
                    entry.Action = Actions.ForMenu[a];
                    Changed();
                    Refresh();
                });
                does.Margin = new Thickness(0, 6, 0, 0);
                children.Add(Kit.Card(where, name, does, entry.Action == Actions.Shortcut ? Kit.Shortcut(entry.Keys, v => { entry.Keys = v; Changed(); }) : null));
            }
            Page("Circle menu", children.ToArray());
        }

        static string Direction(int i, int count)
        {
            string[] names = { "Up", "Up and right", "Right", "Down and right", "Down", "Down and left", "Left", "Up and left" };
            return count == 8 || count == 4 ? names[i * 8 / count] : i == 0 ? "Up" : (i * 12.0 / count).ToString("0.#") + " o'clock";
        }

        void ResizeMenu(int count)
        {
            lock (host.Engine.Sync)
            {
                var spare = Settings.DefaultMenu().Where(d => S.Menu.All(m => m.Keys != d.Keys || m.Action != d.Action)).ToList();
                while (S.Menu.Count > count) S.Menu.RemoveAt(S.Menu.Count - 1);
                while (S.Menu.Count < count)
                {
                    S.Menu.Add(spare.Count > 0 ? spare[0] : new MenuEntry("Empty", ""));
                    if (spare.Count > 0) spare.RemoveAt(0);
                }
            }
            Changed();
        }

        void KeyboardPage()
        {
            string twice = string.Join(" or ", P.Double.Where(d => d.Value.Action == Actions.Keyboard).Select(d => Inputs.Name(Enumerable.Range(0, Inputs.Count).First(i => Inputs.Key(i) == d.Key)).ToLowerInvariant()));
            var voices = new[] { "Windows default" }.Concat(host.Voices).ToArray();
            Page("Keyboard and voice",
                Kit.Heading("Keyboard"),
                Kit.Switch("Write instead of the keyboard", twice == "" ? "The button for the keyboard starts write mode instead" : "Pressing " + twice + " twice starts writing. The keyboard stays closed", S.WriteKeyboard, v => { S.WriteKeyboard = v; Changed(); Refresh(); }),
                S.WriteKeyboard ? null : Kit.Note(twice == "" ? "Give a button \"On-screen keyboard\" to open it with the pen." : "Press " + twice + " twice quickly to open or close it."),
                Kit.Buttons(Kit.Button("Open keyboard", () => { host.ToggleKeyboard(); FadeAway(); })),
                Kit.Switch("The tablet is the keyboard", "The whole tablet covers just the keys, and hovering aims. Off: the pen works as usual", S.KeyboardPen, v => { S.KeyboardPen = v; Changed(); }),
                Kit.Switch("Suggest words", "From a fixed list. What you type isn't stored", S.Suggestions, v => { S.Suggestions = v; Changed(); }),
                Kit.Switch("Show at the top of the screen", null, S.KeyboardTop, v => { S.KeyboardTop = v; Changed(); }),
                Kit.Slide("Size", null, 70, 150, 5, "0'%'", S.KeyboardSize, v => { S.KeyboardSize = v; Changed(); }),
                Kit.Heading("Handwriting"),
                Kit.Switch("Type what I write", P.Touchpad && !P.TapClick ? "In a text box, write a word on the tablet and rest. Moving around isn't mistaken for it" : "Only in touchpad mode with \"Tap to click\" off", S.Handwriting, v => { S.Handwriting = v; Changed(); }),
                Kit.Slide("Rest before typing", "How long the pen stays up before the word is typed", 0.4, 2, 0.1, "0.0 s", S.WritePause, v => { S.WritePause = v; Changed(); }),
                Kit.Note("Joined-up writing works too. During a word, a pen button cancels it. After it's typed, press the button that clicks twice to delete it, and again for the word before. \"Write\" under Modes in the circle menu turns the whole tablet into paper, in any mode, until you turn it off or rest for 20 seconds. Windows reads the words on this PC. Nothing is sent or stored."),
                Kit.Heading("Read aloud"),
                Kit.Note("Select text anywhere, then choose \"Read selection aloud\" from a button, the circle menu or the keyboard. It uses the voices in Windows, on this PC."),
                Kit.Choice("Voice", null, voices, Math.Max(0, Array.IndexOf(voices, S.Voice)), i => { S.Voice = i <= 0 ? "" : voices[i]; Changed(); }),
                Kit.Slide("Speaking speed", null, -5, 5, 1, "+0;-0;0", S.VoiceSpeed, v => { S.VoiceSpeed = v; Changed(); }),
                Kit.Buttons(Kit.Button("Hear it", () => host.TryVoice())),
                Kit.Heading("Voice typing"),
                Kit.Note("The microphone on the keyboard starts the voice typing built into Windows. It types what you say, and Microsoft may process your speech online."));
        }

        void Profiles()
        {
            var name = new TextBox { Text = P.Name };
            name.TextChanged += delegate { if (name.Text.Trim().Length > 0) { P.Name = name.Text.Trim(); Changed(); } };
            var children = new List<UIElement> {
                Kit.Choice("Profile", null, S.Profiles.Select(p => (object)p.Name).ToArray(), S.Active, i => { if (i >= 0) host.SelectProfile(i); }),
                Kit.Card(Kit.Text("Name", 13), name),
                Kit.Buttons(Kit.Button("Copy", host.CopyProfile), Kit.Button("Delete", () => Confirm("Delete \"" + P.Name + "\"?", "Its buttons and settings will be gone.", "Delete", host.DeleteProfile))),
                Kit.Heading("Switch automatically"),
                Kit.Note("Use this profile while one of these apps is in front.") };
            foreach (string app in P.Apps.ToList())
            {
                string a = app;
                children.Add(Kit.Card(Kit.Row(a, null, Kit.Button("Remove", () => { P.Apps.Remove(a); Changed(); Refresh(); }))));
            }
            children.Add(Kit.Buttons(Kit.Button("Add an app", () => Go(PickApp))));
            Page("Profiles", children.ToArray());
        }

        void PickApp()
        {
            var running = Process.GetProcesses().Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0; } catch (InvalidOperationException) { return false; } })
                .Select(p => p.ProcessName).Distinct().OrderBy(n => n).ToList();
            var children = new List<UIElement> { Kit.Note("Open apps. Start the one you want first if it isn't here.") };
            foreach (string app in running)
            {
                string a = app;
                children.Add(Kit.Link(null, a, null, () => { if (!P.Apps.Contains(a)) P.Apps.Add(a); Changed(); Back(); }));
            }
            Page("Choose an app", children.ToArray());
        }

        void Hints()
        {
            Page("Hints and notices",
                Kit.Heading("Near the cursor"),
                Kit.Switch("Tablet edge", "A small arc on the side where the tablet is about to end. Mouse movement only", S.EdgeWarning, v => { S.EdgeWarning = v; Changed(); Refresh(); }),
                Kit.Switch("Beep near the edge", "Faster the closer the pen gets", S.EdgeBeep, v => { S.EdgeBeep = v; Changed(); Refresh(); }),
                S.EdgeBeep ? Kit.Slide("Volume", null, 5, 100, 5, "0'%'", S.BeepVolume, v => { S.BeepVolume = v; Changed(); }) : null,
                S.EdgeWarning || S.EdgeBeep ? Kit.Slide("Distance from the edge", null, 2, 20, 1, "0 mm", S.EdgeMargin, v => { S.EdgeMargin = v; Changed(); }) : null,
                S.EdgeWarning ? Kit.Slide("Size", null, 60, 200, 10, "0'%'", S.HintSize, v => { S.HintSize = v; Changed(); }) : null,
                Kit.Buttons(Kit.Button("Learn where the edges are", () => { host.ShowEdgeTrainer(); FadeAway(); })),
                Kit.Heading("Above the taskbar"),
                Kit.Note("Silent, and gone after two seconds."),
                Kit.Switch("Tablet connected or unplugged", null, S.ConnectionNotice, v => { S.ConnectionNotice = v; Changed(); }),
                Kit.Switch("Pen can't control this app", "Windows blocks it in apps running as administrator", S.AdminWarning, v => { S.AdminWarning = v; Changed(); }),
                Kit.Switch("Choppy signal", "The tablet keeps cutting out for a moment", S.SignalWarning, v => { S.SignalWarning = v; Changed(); }),
                Kit.Switch("Another tablet driver is running", "Two drivers at once make the cursor jump", S.DriverWarning, v => { S.DriverWarning = v; Changed(); }));
        }

        void General()
        {
            var updates = host.Updater.Ready != null
                ? Kit.Buttons(Kit.Button("Install " + host.Updater.Ready.Version + " now", host.InstallUpdate, true))
                : Kit.Buttons(Kit.Button("Check now", host.Updater.Check));
            Page("General",
                Kit.Switch("Start with Windows", null, host.StartWithWindows, v => host.StartWithWindows = v),
                Kit.Switch("Update automatically", "Checks GitHub once a day and installs while you're away from the tablet", S.AutoUpdate, v => { S.AutoUpdate = v; Changed(); }),
                Kit.Card(Kit.Row("Version " + Update.Updater.Current, host.Updater.Status, null), updates),
                Kit.Heading("Help"),
                Kit.Link("\uE7BE", "Set up again", "The guided tour and measurements", () => { host.ShowTutorial(); FadeAway(); }),
                Kit.Link("\uE9D9", "Check my tablet", "Find dead spots, shake and signal trouble", () => { host.ShowCheckup(); FadeAway(); }),
                Kit.Heading("Your settings"),
                Kit.Note("Settings stay on this PC and survive updates and reinstalls."),
                Kit.Buttons(Kit.Button("Save a copy", Export), Kit.Button("Load a copy", Import), Kit.Button("Reset", () => Confirm("Reset everything?", "All profiles and buttons go back to how they came.", "Reset", host.Reset))),
                Kit.Buttons(Kit.Button("Website", () => Open(Host.Website)), Kit.Button("Quit Penchant", host.Quit)));
        }

        void Confirm(string title, string detail, string yes, Action act)
        {
            Go(() => Page(title, Kit.Note(detail), Kit.Buttons(Kit.Button(yes, () => { act(); trail.Clear(); current = null; Go(Home, false); }, true), Kit.Button("Cancel", Back))));
        }

        void Export()
        {
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "Penchant settings.json", Filter = "Penchant settings|*.json" };
            if (ShowDialog(() => d.ShowDialog(this) == true)) SettingsStore.Write(S, d.FileName);
        }

        void Import()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Penchant settings|*.json" };
            if (!ShowDialog(() => d.ShowDialog(this) == true)) return;
            var loaded = SettingsStore.TryRead(d.FileName);
            if (loaded == null) host.Notice.Say("\uE783", "That file isn't a Penchant settings file.", 3);
            else host.Replace(loaded);
        }

        bool ShowDialog(Func<bool> show)
        {
            dialogOpen = true;
            try { return show(); }
            finally { dialogOpen = false; Activate(); }
        }

        void Copy(string text)
        {
            try { Clipboard.SetText(text ?? ""); host.Notice.Say("\uE8C8", "Copied"); }
            catch (System.Runtime.InteropServices.ExternalException) { }    // another program has the clipboard open
        }

        static void Open(string url) { Process.Start(url); }

        /// <summary>For screenshots and tests.</summary>
        internal void Show(string page)
        {
            var pages = new Dictionary<string, Action> { { "home", Home }, { "pointer", Pointer }, { "buttons", Buttons }, { "button", () => EditButton(Inputs.Button1 + 1) }, { "menu", CircleMenu }, { "keyboard", KeyboardPage }, { "experiments", Experiments }, { "game", GamePage }, { "profiles", Profiles }, { "hints", Hints }, { "general", General } };
            trail.Clear();
            current = null;
            if (page != "home") trail.Push(Home);
            Go(pages[page], false);
        }
    }
}
