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

        const int Sweeps = 3, Taps = 5;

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
        bool sweeping, touching, menuTried, useAdvice = true, startWithWindows = true;
        Sample last, contact;
        TabletState shownState;

        TabletModel Model { get { return Host.Tablet.Model ?? TabletModel.Unknown; } }
        Settings S { get { return Host.Engine.Settings; } }

        public Tutorial(Host host) : base(host, "Penchant setup", 680, 520)
        {
            if (host.HadSettings) { startWithWindows = host.StartWithWindows; useAdvice = false; }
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
            Closed += delegate { host.TutorialClosed(); };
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
                Title = "Hover to move", Text = "Hold the pen about a finger's width above the tablet and move it around. The cursor follows without the pen touching anything.",
                Show = () => Bar(() => travel / 250),
                Sample = s => { if (s.Pressure == 0 && last.Time > 0 && s.Time - last.Time < 0.1) travel += SignalStats.Distance(last, s); },
                Done = () => travel > 250
            });
            list.Add(new Step
            {
                Title = "One comfortable sweep", Text = "Hovering, sweep from left to right as far as feels easy, then lift the pen away. Do that three times. This sets your speed.",
                Show = () => Counter(Sweeps, () => sweeps.Count),
                Sample = Sweep, Done = () => sweeps.Count >= Sweeps
            });
            list.Add(new Step
            {
                Title = "Hold it still", Text = "Hover over one spot and keep the pen as still as you can for two seconds. This sets how much shake to smooth out.",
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
                Title = "Find the corners", Text = "Touch the pen down in each corner of the drawing area. When the pen gets close to an edge, a small arc by the cursor tells you which side is running out.",
                Show = Corners, Sample = Corner, Taps = true, Done = () => corners.All(c => c)
            });
            list.Add(new Step
            {
                Title = "Your buttons", Text = "Press each button to see what it does. You can change any of them later from the taskbar icon.",
                Show = ButtonList, Input = (i, down) => { if (down && pressed.Add(i)) stage.Content = ButtonList(); }, Done = () => pressed.Count(i => i != Inputs.Tip) >= Math.Min(2, Model.PenButtons + Model.Buttons)
            });
            int menuButton = MenuButton();
            if (menuButton >= 0)
                list.Add(new Step
                {
                    Title = "The circle menu", Text = "Hold " + Inputs.Name(menuButton).ToLowerInvariant() + ", move the pen toward a choice, and let go. Nothing happens for real while you practise here.",
                    Show = () => { Host.Engine.PracticeMenu = true; return Bar(() => menuTried ? 1 : 0); },
                    Done = () => menuTried, Leave = () => Host.Engine.PracticeMenu = false
                });
            list.Add(new Step { Title = "Ready", Text = "Penchant lives next to the clock. Click the pen icon there any time. If you can't see it, open the ^ arrow and drag it onto the taskbar.", Show = Summary, Done = () => true });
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
            if (index == 0) steps = Build();    // which buttons there are is only known once the tablet is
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
            feedback.Text = done && index > 0 && index < steps.Count - 1 ? "Got it." : "";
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

        void Sweep(Sample s)
        {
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

        List<Tuple<string, string, Action>> Advise()
        {
            var p = S.Current;
            var list = new List<Tuple<string, string, Action>>();
            if (sweeps.Count > 0 && !p.Absolute)
            {
                double v = Advice.Speed(sweeps, System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width);
                list.Add(Tuple.Create("Speed", p.Speed.ToString("0") + " to " + v, (Action)(() => p.Speed = v)));
            }
            if (!double.IsNaN(shake))
            {
                double v = Advice.Smoothing(shake);
                list.Add(Tuple.Create("Smoothing", p.Smoothing.ToString("0") + " to " + v, (Action)(() => p.Smoothing = v)));
            }
            if (peaks.Count > 0)
            {
                double v = Advice.TipPressure(peaks), d = Advice.Steadiness(drifts);
                list.Add(Tuple.Create("Tap pressure", p.TipPressure.ToString("0") + "% to " + v + "%", (Action)(() => p.TipPressure = v)));
                list.Add(Tuple.Create("Click steadiness", p.Steadiness.ToString("0.0") + " to " + d.ToString("0.0") + " mm", (Action)(() => p.Steadiness = d)));
            }
            return list;
        }

        UIElement Summary()
        {
            frame = null;
            var advice = Advise();
            var children = new List<UIElement>();
            if (advice.Count > 0)
            {
                children.Add(Kit.Switch("Use what suits your hand", string.Join("     ", advice.Select(a => a.Item1 + " " + a.Item2)), useAdvice, v => useAdvice = v));
            }
            children.Add(Kit.Switch("Start with Windows", "So the tablet works as soon as you sign in", startWithWindows, v => startWithWindows = v));
            children.Add(Kit.Switch("Update automatically", "Checks GitHub once a day. Your settings are always kept", S.AutoUpdate, v => S.AutoUpdate = v));
            var stack = Kit.Stack(children.ToArray());
            stack.VerticalAlignment = VerticalAlignment.Center;
            return stack;
        }

        void Finish()
        {
            if (useAdvice) foreach (var a in Advise()) a.Item3();
            if (Host.StartWithWindows != startWithWindows) Host.StartWithWindows = startWithWindows;
            LearnSurface();
            Host.Save();
        }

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
