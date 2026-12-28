using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Penchant.Core;
using Penchant.Tablets;

namespace Penchant.Ui
{
    /// <summary>The settings the tutorial can work out, so whole sets can be compared and swapped.</summary>
    class Feel
    {
        public double Speed, Acceleration, Smoothing, TipPressure, Steadiness, TapDrag, DoublePress;

        public static Feel Of(Profile p, Settings s)
        {
            return new Feel { Speed = p.Speed, Acceleration = p.Acceleration, Smoothing = p.Smoothing, TipPressure = p.TipPressure, Steadiness = p.Steadiness, TapDrag = p.TapDrag, DoublePress = s.DoublePress };
        }

        public void Use(Profile p, Settings s)
        {
            p.Speed = Speed; p.Acceleration = Acceleration; p.Smoothing = Smoothing; p.TipPressure = TipPressure; p.Steadiness = Steadiness; p.TapDrag = TapDrag;
            s.DoublePress = DoublePress;
        }
    }

    /// <summary>Teaches the basics by having you do them, and measures your hand along the way.</summary>
    class Tutorial : GuideWindow
    {
        class Step
        {
            public string Title, Text;
            public Func<UIElement> Show;
            public Action<Sample> Sample;
            public Action<int, bool> Input;
            public Func<bool> Done;
            public Action Leave;
            public bool Taps;       // tapping is part of the step, so it shouldn't also press what's under the cursor
        }

        const int Sweeps = 3, Taps = 5, DoubleTaps = 3;

        List<Step> steps;
        readonly TextBlock title = Kit.Text("", 24, "Fg", true), text = Kit.Text("", 14, "FgDim"), feedback = Kit.Text("", 14, "Good");
        readonly ContentControl stage = new ContentControl();
        readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Button next, back, skip;
        int index = -1;
        double shownAt;

        // measurements
        readonly List<double> sweeps = new List<double>(), peaks = new List<double>(), drifts = new List<double>();
        readonly List<Sample> still = new List<Sample>();
        readonly bool[] corners = new bool[4];
        readonly HashSet<int> pressed = new HashSet<int>();
        double travel, shake = double.NaN, sweepFrom, sweepTo, contactPeak, contactDrift;
        double maxX, maxY;
        bool sweeping, touching, menuTried, finished, startWithWindows = true;
        readonly List<double> gaps = new List<double>(), pressGaps = new List<double>();
        bool skipLift;
        double liftedAt = -10, buttonAt = -10;
        int lastButton = -1;
        readonly bool touchBefore;
        readonly Feel before, basic;
        Feel chosen;
        bool wantsBest;     // the recommended set is worked out again each time, so remember the choice rather than the set
        readonly int activeBefore;
        TextBox practice;
        Sample last, contact;
        TabletState shownState;

        TabletModel Model { get { return Host.Tablet.Model ?? TabletModel.Unknown; } }
        bool Touch { get { return S.Current.Touchpad; } }
        Settings S { get { return Host.Engine.Settings; } }

        public Tutorial(Host host) : base(host, "Penchant setup", 700, 560)
        {
            if (host.HadSettings) startWithWindows = host.StartWithWindows;
            // Measure in the profile for everyday use, not in one for a game.
            activeBefore = S.Active;
            int everyday = S.Current.Absolute ? S.Profiles.FindIndex(p => !p.Absolute) : S.Active;
            if (everyday >= 0) S.Active = everyday;
            touchBefore = S.Current.Touchpad;
            before = Feel.Of(S.Current, S);
            basic = Feel.Of(new Profile(), new Settings());
            next = Kit.Button("Next", Next, true);
            back = Kit.Button("Back", () => Show(index - 1));
            skip = Kit.Button("Skip setup", Close);
            next.Margin = back.Margin = new Thickness(8, 0, 0, 0);

            var bar = new DockPanel { Margin = new Thickness(28, 12, 28, 22), LastChildFill = false };
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            bar.Children.Add(skip);
            dots.Margin = new Thickness(20, 0, 0, 0);
            bar.Children.Add(dots);
            bar.Children.Add(next);
            bar.Children.Add(back);

            var root = new DockPanel();
            var top = Kit.Stack(title, text);
            top.Margin = new Thickness(28, 24, 28, 0);
            text.Margin = new Thickness(0, 6, 0, 0);
            feedback.Margin = new Thickness(28, 0, 28, 0);
            feedback.Height = 22;
            stage.Margin = new Thickness(28, 14, 28, 8);
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bar, Dock.Bottom);
            DockPanel.SetDock(feedback, Dock.Bottom);
            foreach (UIElement e in new UIElement[] { top, bar, feedback, stage }) root.Children.Add(e);
            Content = root;

            steps = Build();
            Closed += delegate
            {
                host.HideKeyboard();
                if (!finished) { before.Use(S.Current, S); S.Current.Touchpad = touchBefore; }
                if (S.Active == everyday && !finished) S.Active = activeBefore;
                host.TutorialClosed();
            };
            Show(0);
        }

        List<Step> Build()
        {
            var list = new List<Step>();
            list.Add(new Step
            {
                Title = Host.HadSettings ? "Welcome back" : "Welcome to Penchant",
                Text = Host.HadSettings ? "Your profiles and buttons are still here. Run through this to fine-tune them, or skip it and carry on."
                    : "Two minutes with your pen, and it will be set up for the way your hand moves.",
                Show = Welcome,
                Done = () => Host.Tablet.State == TabletState.Connected
            });
            list.Add(new Step
            {
                Title = "How should it move?", Text = "You can switch any time, from the taskbar icon or under Modes in the circle menu.",
                Show = ChooseMovement, Done = () => true
            });
            list.Add(new Step
            {
                Title = Touch ? "Touch to move" : "Hover to move",
                Text = Touch ? "Rest the pen on the tablet and slide it around, like a finger on a laptop's touchpad. Lift it, put it down somewhere else, and carry on: the cursor waits for you."
                    : "Hold the pen about a finger's width above the tablet and move it around. The cursor follows without the pen touching anything.",
                Show = () => Bar(() => travel / 250),
                Sample = s => { if (Moving(s) && Moving(last) && s.Time - last.Time < 0.1) travel += SignalStats.Distance(last, s); },
                Done = () => travel > 250
            });
            list.Add(new Step
            {
                Title = "One comfortable sweep", Text = (Touch ? "Touch down on the left and slide right" : "Hovering, sweep from left to right") + " as far as feels easy, then lift the pen away. Do that three times. This sets your speed.",
                Show = () => Counter(Sweeps, () => sweeps.Count),
                Sample = Sweep, Done = () => sweeps.Count >= Sweeps
            });
            list.Add(new Step
            {
                Title = "Hold it still", Text = (Touch ? "Rest the pen on one spot" : "Hover over one spot") + " and keep it as still as you can for two seconds. This sets how much shake to smooth out.",
                Show = () => { still.Clear(); return Bar(() => double.IsNaN(shake) ? (still.Count == 0 ? 0 : (still[still.Count - 1].Time - still[0].Time) / 2) : 1); },
                Sample = Still, Done = () => !double.IsNaN(shake)
            });
            list.Add(new Step
            {
                Title = "Tap to click", Text = "Tap the tablet five times, as lightly as you'd like a click to be.",
                Show = () => Counter(Taps, () => peaks.Count),
                Sample = Tap, Taps = true, Done = () => peaks.Count >= Taps
            });
            list.Add(new Step
            {
                Title = "Double-tap", Text = "Tap twice quickly, three times over, the way you'd open a file." + (Touch ? " To drag something later: tap, touch again right away, and slide." : ""),
                Show = () => { liftedAt = -10; return Counter(DoubleTaps, () => gaps.Count); },
                Sample = DoubleTap, Taps = true, Done = () => gaps.Count >= DoubleTaps
            });
            list.Add(new Step
            {
                Title = "Find the corners", Text = "Touch the pen down in each corner of the drawing area. When the pen gets close to an edge, a small arc by the cursor tells you which side is running out.",
                Show = Corners, Sample = Corner, Taps = true, Done = () => corners.All(c => c)
            });
            list.Add(new Step
            {
                Title = "Your buttons", Text = "Press each button to see what it does. You can change any of them later from the taskbar icon.",
                Show = ButtonList, Input = (i, down) => { if (down && pressed.Add(i)) stage.Content = ButtonList(); }, Done = () => pressed.Count(i => i != Inputs.Tip) >= Math.Min(2, Model.PenButtons + Model.Buttons)
            });
            string opens = string.Join(" or ", new[] { Inputs.Pen1, Inputs.Pen2 }.Where(i => S.Current.Double.ContainsKey(Inputs.Key(i)) && S.Current.Double[Inputs.Key(i)].Action == Actions.Keyboard).Select(i => i == Inputs.Pen1 ? "1" : "2"));
            if (Model.PenButtons > 0 && opens != "")
                list.Add(new Step
                {
                    Title = "Type with the pen", Text = "Press pen button " + opens + " twice quickly. A keyboard opens and the whole tablet becomes its keys: hover to aim, tap to type. Try typing \"hello\".",
                    Show = Practice, Input = KeyboardPress, Done = () => practice != null && practice.Text.Trim().Length >= 3, Leave = Host.HideKeyboard
                });
            int menuButton = MenuButton();
            if (menuButton >= 0)
                list.Add(new Step
                {
                    Title = "The circle menu", Text = "Hold " + Inputs.Name(menuButton).ToLowerInvariant() + ", move the pen toward a choice, and let go. Nothing happens for real while you practise here.",
                    Show = () => { Host.Engine.PracticeMenu = true; return Bar(() => menuTried ? 1 : 0); },
                    Done = () => menuTried, Leave = () => Host.Engine.PracticeMenu = false
                });
            list.Add(new Step
            {
                Title = "Made for your hand", Text = "Pick a set, then move the pen around and feel the difference. Whatever is picked is what you get.",
                Show = Compare, Done = () => true
            });
            list.Add(new Step { Title = "Ready", Taps = false, Text = "Penchant lives next to the clock. Click the pen icon there any time. If you can't see it, open the ^ arrow and drag it onto the taskbar.", Show = Summary, Done = () => true });
            return list;
        }

        int MenuButton()
        {
            for (int i = 0; i < Inputs.Count; i++) if (S.Current.Get(i, false).Action == Actions.Menu && (i < Inputs.Button1 || i - Inputs.Button1 < Model.Buttons)) return i;
            return -1;
        }

        // ---- moving through the steps ----

        internal void Show(int i)
        {
            if (index >= 0 && steps[index].Leave != null) steps[index].Leave();
            index = i;
            shownAt = Host.Now;
            var step = steps[i];
            title.Text = step.Title;
            text.Text = step.Text;
            stage.Content = step.Show();
            back.Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
            skip.Visibility = i == steps.Count - 1 ? Visibility.Collapsed : Visibility.Visible;
            dots.Children.Clear();
            for (int d = 0; d < steps.Count; d++)
            {
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0) };
                dot.SetResourceReference(Shape.FillProperty, d == i ? "Accent" : "Groove");
                dot.Opacity = d <= i ? 1 : 0.4;
                dots.Children.Add(dot);
            }
            OnFrame();
        }

        void Next()
        {
            if (index < 2) steps = Build();     // the steps depend on the tablet, and on how it should move
            if (index < steps.Count - 1) { Show(index + 1); return; }
            Finish();
            Close();
        }

        protected override void OnFrame()
        {
            if (index < 0) return;
            bool done = steps[index].Done();
            // Give up after a while, so someone with only a pen can always reach the buttons.
            Host.Engine.MuteTip = steps[index].Taps && !done && Host.Now - shownAt < 25;
            next.Content = index == steps.Count - 1 ? "Start using it" : done ? "Next" : index == 0 ? "Next" : "Skip this";
            next.IsEnabled = index != 0 || done;
            feedback.Text = done && index > 1 && index != steps.Count - 2 && index < steps.Count - 1 ? "Got it." : "";
            if (index == 0 && shownState != Host.Tablet.State) stage.Content = Welcome();
            if (frame != null) frame();
        }

        protected override void OnSample(Sample s)
        {
            if (steps[index].Sample != null) steps[index].Sample(s);
            last = s;
        }

        protected override void OnInput(int input, bool down) { if (steps[index].Input != null) steps[index].Input(input, down); }
        protected override void OnPick(int choice) { menuTried = true; }

        // ---- measuring ----

        /// <summary>Whether this position would move the cursor.</summary>
        bool Moving(Sample s) { return s.Time > 0 && (Touch ? s.RawPressure > 0 : s.Pressure == 0); }

        void Sweep(Sample s)
        {
            if (Touch && s.RawPressure == 0) { if (sweeping) EndSweep(); return; }
            if (sweeping && s.Time - last.Time > 0.1) EndSweep();
            if (!sweeping) { sweeping = true; sweepFrom = sweepTo = s.X; }
            sweepFrom = Math.Min(sweepFrom, s.X);
            sweepTo = Math.Max(sweepTo, s.X);
        }

        // Also called when the pen has been away for a moment, so the last sweep counts straight away.
        void EndSweep()
        {
            sweeping = false;
            if (sweepTo - sweepFrom > 12 && sweeps.Count < Sweeps) sweeps.Add(sweepTo - sweepFrom);
        }

        void Still(Sample s)
        {
            if (!double.IsNaN(shake)) return;
            if (Touch && s.RawPressure == 0) { still.Clear(); return; }
            if (still.Count > 0 && (s.Time - still[still.Count - 1].Time > 0.1 || SignalStats.Distance(still[0], s) > 3)) still.Clear();
            still.Add(s);
            if (s.Time - still[0].Time > 2) shake = SignalStats.Spread(still);
        }

        void Tap(Sample s)
        {
            if (s.RawPressure > 0)
            {
                if (!touching) { touching = true; contact = s; contactPeak = contactDrift = 0; }
                contactPeak = Math.Max(contactPeak, s.Pressure);
                contactDrift = Math.Max(contactDrift, SignalStats.Distance(contact, s));
            }
            else if (touching)
            {
                touching = false;
                if (s.Time - contact.Time < 0.8 && peaks.Count < Taps) { peaks.Add(contactPeak); drifts.Add(contactDrift); }
            }
        }

        void DoubleTap(Sample s)
        {
            bool on = s.RawPressure > 0;
            if (on && !touching)
            {
                double gap = s.Time - liftedAt;
                if (gap > 0.02 && gap < 0.5 && gaps.Count < DoubleTaps) { gaps.Add(gap); liftedAt = -10; skipLift = true; }
            }
            if (!on && touching) { if (!skipLift) liftedAt = s.Time; skipLift = false; }
            touching = on;
        }

        void KeyboardPress(int input, bool down)
        {
            if (!down || input < Inputs.Pen1 || input > Inputs.Pen2) return;
            double gap = Host.Now - buttonAt;
            if (input != lastButton || gap > 0.7) { buttonAt = Host.Now; lastButton = input; return; }
            buttonAt = -10;
            pressGaps.Add(gap);
            Host.ToggleKeyboard();
            practice.Focus();
        }

        void Corner(Sample s)
        {
            if (s.RawPressure == 0) return;
            maxX = Math.Max(maxX, s.RawX);
            maxY = Math.Max(maxY, s.RawY);
            double x = s.X / Model.Width, y = s.Y / Model.Height;
            if (Math.Min(x, 1 - x) > 0.2 || Math.Min(y, 1 - y) > 0.2) return;
            int c = (x > 0.5 ? 1 : 0) + (y > 0.5 ? 2 : 0);
            if (!corners[c]) { corners[c] = true; stage.Content = Corners(); }
        }

        // ---- what each step shows ----

        Action frame;

        UIElement Welcome()
        {
            frame = null;
            shownState = Host.Tablet.State;
            bool ok = shownState == TabletState.Connected;
            string detail = ok ? "Found it. Pick up the pen and press Next."
                : shownState == TabletState.Unrecognised ? "Something is plugged in, but Penchant doesn't know this model yet. You can ask for it from the taskbar icon."
                : shownState == TabletState.Busy ? "Another program is using it. Close other tablet drivers and try again." : "Plug it in with its USB cable.";
            return Centre(Kit.Card(Kit.Row(ok || shownState == TabletState.Busy ? Model.Name : "Looking for your tablet...", detail, null, ok ? "\uE73E" : "\uE88E")));
        }

        UIElement Bar(Func<double> value)
        {
            var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            var groove = new Border { Width = 380, Height = 6, CornerRadius = new CornerRadius(3), Child = fill };
            groove.SetResourceReference(Border.BackgroundProperty, "Control");
            frame = () => fill.Width = Math.Max(0, Math.Min(1, value())) * 380;
            return Centre(groove);
        }

        UIElement Counter(int count, Func<int> value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < count; i++) row.Children.Add(new Ellipse { Width = 34, Height = 34, Margin = new Thickness(9), StrokeThickness = 2 });
            frame = delegate
            {
                if (sweeping && Host.Now - last.Time > 0.12) EndSweep();
                for (int i = 0; i < count; i++)
                {
                    var circle = (Ellipse)row.Children[i];
                    circle.SetResourceReference(Shape.StrokeProperty, i < value() ? "Accent" : "Groove");
                    if (i < value()) circle.SetResourceReference(Shape.FillProperty, "Accent"); else circle.Fill = null;
                }
            };
            return Centre(row);
        }

        UIElement Corners()
        {
            frame = null;
            double h = 190, w = Math.Min(480, h * Model.Width / Model.Height);
            var grid = new Grid();
            for (int i = 0; i < 4; i++)
            {
                var dot = new Ellipse
                {
                    Width = 26, Height = 26, Margin = new Thickness(10), StrokeThickness = 2,
                    HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom
                };
                dot.SetResourceReference(Shape.StrokeProperty, corners[i] ? "Accent" : "Groove");
                if (corners[i]) dot.SetResourceReference(Shape.FillProperty, "Accent");
                grid.Children.Add(dot);
            }
            var pad = Kit.Card();
            pad.Child = grid;
            pad.Width = w;
            pad.Height = h;
            pad.Padding = new Thickness(0);
            return Centre(pad);
        }

        UIElement ButtonList()
        {
            frame = null;
            var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var inputs = Enumerable.Range(Inputs.Pen1, Math.Min(3, Model.PenButtons)).Concat(Enumerable.Range(Inputs.Button1, Math.Min(Inputs.MaxButtons, Model.Buttons)));
            foreach (int i in inputs)
            {
                var b = S.Current.Get(i, false);
                var card = Kit.Card(Kit.Text(Inputs.Name(i), 13, "Fg", true), Kit.Text(b.Action == Actions.Shortcut ? b.Value : b.Action, 12, "FgDim"));
                card.Width = 188;
                card.Margin = new Thickness(4);
                if (pressed.Contains(i)) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
                wrap.Children.Add(card);
            }
            return new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        UIElement ChooseMovement()
        {
            frame = null;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Option("\uEFA5", "Like a touchpad", "Touch to move, tap to click. Lift the pen and the cursor stays put. Best for everyday use.", Touch, () => PickMovement(true)));
            row.Children.Add(Option("\uE70F", "Hovering", "The cursor follows the pen through the air, and touching clicks. Quick, but takes a steadier hand.", !Touch, () => PickMovement(false)));
            return Centre(row);
        }

        void PickMovement(bool touch)
        {
            Host.Engine.ReleaseAll();
            S.Current.Touchpad = touch;
            sweeps.Clear(); peaks.Clear(); drifts.Clear(); gaps.Clear();
            travel = 0; shake = double.NaN;
            stage.Content = ChooseMovement();
        }

        static UIElement Option(string glyph, string name, string detail, bool on, Action click)
        {
            var icon = Kit.Icon(glyph, 26);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(0, 4, 0, 12);
            var button = new Button { Style = Kit.Find("Quiet"), Width = 260, Height = 170, Padding = new Thickness(16), VerticalContentAlignment = VerticalAlignment.Top, Content = Kit.Stack(icon, Kit.Text(name, 15, "Fg", true), Kit.Text(detail, 13, "FgDim")) };
            button.Click += delegate { click(); };
            var card = Kit.Card();
            card.Child = button;
            card.Padding = new Thickness(0);
            card.Margin = new Thickness(6);
            card.BorderThickness = new Thickness(on ? 2 : 1);
            if (on) { card.SetResourceReference(Border.BorderBrushProperty, "Accent"); icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }
            return card;
        }

        UIElement Practice()
        {
            frame = null;
            practice = new TextBox { Width = 420, FontSize = 18, Text = practice == null ? "" : practice.Text };
            var box = practice;
            box.Loaded += delegate { box.Focus(); box.CaretIndex = box.Text.Length; };
            return Centre(box);
        }

        /// <summary>What was measured, on top of settings known to work well. Anything skipped stays at its basic value.</summary>
        Feel Recommend()
        {
            var f = Feel.Of(new Profile(), new Settings());
            if (sweeps.Count > 0) f.Speed = Advice.Speed(sweeps, System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width);
            if (!double.IsNaN(shake)) f.Smoothing = Advice.Smoothing(shake);
            if (peaks.Count > 0) { f.TipPressure = Advice.TipPressure(peaks); f.Steadiness = Advice.Steadiness(drifts); }
            if (gaps.Count > 0) f.TapDrag = Advice.TapDrag(gaps);
            if (pressGaps.Count > 0) f.DoublePress = Advice.DoublePress(pressGaps);
            return f;
        }

        UIElement Compare()
        {
            frame = null;
            var best = Recommend();
            var sets = new List<KeyValuePair<string, Feel>> { new KeyValuePair<string, Feel>("Basic", basic) };
            if (Host.HadSettings) sets.Add(new KeyValuePair<string, Feel>("Yours before", before));
            sets.Add(new KeyValuePair<string, Feel>("Recommended", best));
            int picked = wantsBest ? -1 : sets.FindIndex(x => x.Value == chosen);
            bool measured = sweeps.Count > 0 || !double.IsNaN(shake) || peaks.Count > 0 || gaps.Count > 0;
            if (picked < 0) picked = wantsBest || measured || !Host.HadSettings ? sets.Count - 1 : 1;    // clicking through shouldn't change anything
            if (picked == sets.Count - 1) wantsBest = true;
            chosen = sets[picked].Value;
            chosen.Use(S.Current, S);

            var grid = new Grid { Width = 610 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < sets.Count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
            var glow = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2) };
            glow.SetResourceReference(Border.BorderBrushProperty, "Accent");
            glow.SetResourceReference(Border.BackgroundProperty, "Card");
            Grid.SetColumn(glow, picked + 1);
            Grid.SetRowSpan(glow, 20);
            grid.Children.Add(glow);

            Line(grid, "", null, sets.Select(x => x.Key).ToArray(), picked, true);
            Action<string, string, Func<Feel, string>> row = (name, why, show) => Line(grid, name, why, sets.Select(x => show(x.Value)).ToArray(), picked, false);
            row("Speed", sweeps.Count == 0 ? "not measured" : "you sweep " + sweeps.Average().ToString("0") + " mm", f => f.Speed.ToString("0"));
            row("Smoothing", double.IsNaN(shake) ? "not measured" : shake.ToString("0.00") + " mm of shake", f => f.Smoothing.ToString("0"));
            row("Acceleration", "fast strokes go further", f => f.Acceleration.ToString("0"));
            if (Touch) row("Tap-and-drag time", gaps.Count == 0 ? "not measured" : "from your double-taps", f => f.TapDrag.ToString("0.00") + " s");
            else
            {
                row("Tap pressure", peaks.Count == 0 ? "not measured" : "your lightest tap: " + peaks.Min().ToString("0") + "%", f => f.TipPressure.ToString("0") + "%");
                row("Click steadiness", drifts.Count == 0 ? "not measured" : "how far your taps slip", f => f.Steadiness.ToString("0.0") + " mm");
            }
            row("Double-press time", pressGaps.Count == 0 ? "not measured" : "from opening the keyboard", f => f.DoublePress.ToString("0.00") + " s");

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < sets.Count; i++)
            {
                var set = sets[i].Value;
                var use = Kit.Button(i == picked ? "In use" : "Try it", () => { Host.Engine.ReleaseAll(); chosen = set; wantsBest = set == best; stage.Content = Compare(); }, i == picked);
                use.Margin = new Thickness(12, 8, 12, 10);
                Grid.SetColumn(use, i + 1);
                Grid.SetRow(use, grid.RowDefinitions.Count - 1);
                grid.Children.Add(use);
            }
            return Centre(grid);
        }

        static void Line(Grid grid, string name, string why, string[] values, int picked, bool head)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Kit.Stack(Kit.Text(name, 13.5), why == null ? null : Kit.Text(why, 11.5, "FgDim"));
            label.Margin = new Thickness(4, 5, 0, 5);
            Grid.SetRow(label, r);
            grid.Children.Add(label);
            for (int i = 0; i < values.Length; i++)
            {
                var v = Kit.Text(values[i], head ? 13 : 14.5, i == picked ? "Fg" : "FgDim", i == picked);
                v.HorizontalAlignment = HorizontalAlignment.Center;
                v.VerticalAlignment = VerticalAlignment.Center;
                if (head) v.Margin = new Thickness(0, 9, 0, 4);
                Grid.SetRow(v, r);
                Grid.SetColumn(v, i + 1);
                grid.Children.Add(v);
            }
        }

        UIElement Summary()
        {
            frame = null;
            var stack = Kit.Stack(
                Kit.Switch("Start with Windows", "So the tablet works as soon as you sign in", startWithWindows, v => startWithWindows = v),
                Kit.Switch("Update automatically", "Checks GitHub once a day. Your settings are always kept", S.AutoUpdate, v => S.AutoUpdate = v));
            stack.VerticalAlignment = VerticalAlignment.Center;
            return stack;
        }

        void Finish()
        {
            finished = true;
            if (chosen != null) chosen.Use(S.Current, S);
            if (Host.StartWithWindows != startWithWindows) Host.StartWithWindows = startWithWindows;
            LearnSurface();
            Host.Save();
        }

        /// <summary>For screenshots: as if someone had done every step.</summary>
        internal void Pretend()
        {
            sweeps.AddRange(new[] { 58.0, 63, 61 });
            shake = 0.09;
            peaks.AddRange(new[] { 14.0, 19, 23 });
            drifts.AddRange(new[] { 0.4, 0.5, 0.3 });
            gaps.AddRange(new[] { 0.14, 0.17, 0.15 });
            pressGaps.Add(0.21);
        }

        internal int StepCount { get { return steps.Count; } }

        // Remember it if the tablet reaches further than its listed size.
        void LearnSurface()
        {
            if (maxX <= Model.MaxX && maxY <= Model.MaxY) return;
            Surface s;
            if (!S.Surfaces.TryGetValue(Model.Name, out s)) S.Surfaces[Model.Name] = s = new Surface { MaxX = Model.MaxX, MaxY = Model.MaxY, MaxPressure = Model.MaxPressure };
            s.MaxX = Math.Max(s.MaxX, maxX);
            s.MaxY = Math.Max(s.MaxY, maxY);
            Host.Engine.SetTablet(Model);
        }

        static UIElement Centre(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
    }
}
