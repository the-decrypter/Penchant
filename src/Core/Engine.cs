using System;
using Penchant.Tablets;

namespace Penchant.Core
{
    public struct ScreenArea
    {
        public int X, Y, Width, Height;
        public ScreenArea(int x, int y, int width, int height) { X = x; Y = y; Width = width; Height = height; }
    }

    [Flags]
    public enum Edges { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, PenLost = 16 }

    /// <summary>Everything the engine does to the PC. Tests swap in a fake.</summary>
    public interface IOutput
    {
        void Move(int x, int y);
        void GetCursor(out int x, out int y);
        void Button(string button, bool down);
        void Wheel(int delta);
        void Keys(string shortcut, bool down);
        void Open(string path);
        ScreenArea Screen(int monitor);
        void ShowMenu(int x, int y, int selected);
        void HideMenu();
        void ShowEdges(int x, int y, Edges edges);
    }

    /// <summary>One pen position, in millimetres, before smoothing. Used by the tutorial and the tablet check.</summary>
    public struct Sample
    {
        public double Time, X, Y, Pressure;     // pressure in percent
        public int RawX, RawY, RawPressure, TiltX, TiltY;
    }

    public enum Command { OpenPanel, ProfileChanged, PauseChanged }

    /// <summary>Turns tablet reports into mouse movement, clicks and shortcuts.</summary>
    public class Engine
    {
        const double PenTimeout = 0.15;     // seconds without a report before the pen counts as gone

        readonly IOutput output;
        readonly OneEuroFilter filterX = new OneEuroFilter(), filterY = new OneEuroFilter();
        readonly Binding[] active = new Binding[Inputs.Count];
        TabletModel tablet = TabletModel.Unknown;
        Surface surface = new Surface();

        bool penPresent, frozen, scrolling, precision;
        double lastPenTime, lastX, lastY, anchorX, anchorY, cursorX, cursorY, wheelRest, holdUntil;
        int layerHeld;

        bool menuOpen, menuSticky, menuAnchored;
        int menuInput, menuSelected;
        double menuX, menuY, menuOpened;

        Edges edges;
        double edgesShown;

        public readonly object Sync = new object();
        public Settings Settings;
        public bool Paused;

        /// <summary>Tutorial and tablet check: the pen still moves and taps, but buttons only report that they were pressed.</summary>
        public bool ListenOnly;
        /// <summary>With ListenOnly: let the circle menu open, without sending what was picked.</summary>
        public bool PracticeMenu;
        /// <summary>With ListenOnly: taps don't click either.</summary>
        public bool MuteTip;

        public readonly bool[] Pressed = new bool[Inputs.Count];

        // These are raised on the tablet thread.
        public event Action<Command> Requested;
        public event Action<Sample> Sampled;
        public event Action<int, bool> InputChanged;
        public event Action<int> MenuPicked;

        public Engine(IOutput output, Settings settings) { this.output = output; Settings = settings; }

        public void SetTablet(TabletModel model)
        {
            lock (Sync)
            {
                tablet = model;
                Surface learned;
                surface = Settings.Surfaces.TryGetValue(model.Name, out learned) ? learned
                    : new Surface { MaxX = model.MaxX, MaxY = model.MaxY, MaxPressure = model.MaxPressure };
            }
        }

        public void Process(TabletReport r, double now)
        {
            lock (Sync)
            {
                if (r.HasButtons)
                    for (int i = 0; i < Inputs.MaxButtons; i++) Set(Inputs.Button1 + i, (r.Buttons & (1u << i)) != 0, now);
                if (r.Wheel != 0)
                {
                    int input = r.Wheel > 0 ? Inputs.WheelUp : Inputs.WheelDown;
                    for (int i = Math.Min(5, Math.Abs(r.Wheel)); i > 0; i--) { Set(input, true, now); Set(input, false, now); }
                }
                if (r.OutOfRange) PenGone();
                else if (r.HasPen) Pen(r, now);
            }
        }

        void Pen(TabletReport r, double now)
        {
            // Some tablets reach further, or report finer pressure, than their listed specs.
            if (r.X > surface.MaxX) surface.MaxX = r.X;
            if (r.Y > surface.MaxY) surface.MaxY = r.Y;
            if (r.Pressure > surface.MaxPressure) surface.MaxPressure = surface.MaxPressure * 2 + 1;

            var p = Settings.Current;
            double x = r.X / surface.MaxX, y = r.Y / surface.MaxY, width = tablet.Width, height = tablet.Height;
            double pressure = Math.Min(100, r.Pressure / surface.MaxPressure * 100);

            if (Sampled != null)
                Sampled(new Sample { Time = now, X = x * width, Y = y * height, Pressure = pressure, RawX = r.X, RawY = r.Y, RawPressure = r.Pressure, TiltX = r.TiltX, TiltY = r.TiltY });

            double t;
            switch (p.Rotation)
            {
                case 90: t = x; x = 1 - y; y = t; break;
                case 180: x = 1 - x; y = 1 - y; break;
                case 270: t = x; x = y; y = 1 - t; break;
            }
            if (p.Rotation % 180 != 0) { t = width; width = height; height = t; }

            double dt = now - lastPenTime;
            bool arrived = !penPresent || dt > 0.1;
            lastPenTime = now;
            penPresent = true;
            if (arrived) { filterX.Reset(); filterY.Reset(); dt = 0.005; }
            dt = Math.Max(0.001, dt);

            double mx = x * width, my = y * height;
            if (p.Smoothing > 0)
            {
                double cutoff = 25 * Math.Pow(0.03, p.Smoothing / 100);
                mx = filterX.Next(mx, dt, cutoff, 0.08);
                my = filterY.Next(my, dt, cutoff, 0.08);
            }

            if (arrived)
            {
                int cx, cy;
                output.GetCursor(out cx, out cy);
                cursorX = cx; cursorY = cy;
                lastX = mx; lastY = my;
            }
            if (menuOpen) TrackMenu(mx, my);
            CheckEdges(p, x * width, y * height, width, height, now);

            // Buttons go before movement, so a click lands where the cursor already is.
            int touching = r.Eraser ? Inputs.Eraser : Inputs.Tip, other = r.Eraser ? Inputs.Tip : Inputs.Eraser;
            Set(other, false, now);
            Set(touching, Pressed[touching] ? pressure > p.TipPressure * 0.6 : pressure >= Math.Max(0.1, p.TipPressure), now);
            for (int i = 0; i < 3; i++) Set(Inputs.Pen1 + i, (r.PenButtons & (1 << i)) != 0, now);

            p = Settings.Current;
            double dx = mx - lastX, dy = my - lastY;
            if (Paused || menuOpen) { lastX = mx; lastY = my; return; }
            if (frozen)
            {
                double fx = mx - anchorX, fy = my - anchorY;
                if (fx * fx + fy * fy <= p.Steadiness * p.Steadiness) { lastX = mx; lastY = my; return; }
                frozen = false;
            }
            lastX = mx; lastY = my;

            if (scrolling)
            {
                wheelRest += (p.InvertScroll ? dy : -dy) * p.ScrollSpeed;
                int whole = (int)wheelRest;
                if (whole != 0) { output.Wheel(whole); wheelRest -= whole; }
                return;
            }
            if (now < holdUntil) return;

            if (p.Absolute) MoveToSpot(p, mx / width, my / height, width / height);
            else if (!arrived)
            {
                double mmPerSecond = Math.Sqrt(dx * dx + dy * dy) / dt;
                double boost = Math.Min(1, Math.Max(0, (mmPerSecond - 30) / 220));
                double gain = p.Speed * (1 + p.Acceleration / 100 * 1.8 * boost) * (precision ? 0.3 : 1);
                Place(cursorX + dx * gain, cursorY + dy * gain);
            }
        }

        void MoveToSpot(Profile p, double x, double y, double tabletShape)
        {
            var s = output.Screen(p.Monitor);
            double w = p.Area / 100, h = p.Area / 100;
            if (p.KeepShape)
            {
                double screenShape = (double)s.Width / s.Height;
                if (screenShape > tabletShape) h *= tabletShape / screenShape;
                else w *= screenShape / tabletShape;
            }
            double u = Math.Max(0, Math.Min(1, (x - (1 - w) / 2) / w)), v = Math.Max(0, Math.Min(1, (y - (1 - h) / 2) / h));
            Place(s.X + u * (s.Width - 1), s.Y + v * (s.Height - 1));
        }

        void Place(double x, double y)
        {
            var all = output.Screen(-1);
            cursorX = Math.Max(all.X, Math.Min(all.X + all.Width - 1, x));
            cursorY = Math.Max(all.Y, Math.Min(all.Y + all.Height - 1, y));
            output.Move((int)Math.Round(cursorX), (int)Math.Round(cursorY));
        }

        // ---- edge hint ----

        void CheckEdges(Profile p, double x, double y, double width, double height, double now)
        {
            var near = Edges.None;
            if (Settings.EdgeWarning && !p.Absolute && !Paused && !menuOpen)
            {
                if (Near(x, Edges.Left)) near |= Edges.Left;
                if (Near(width - x, Edges.Right)) near |= Edges.Right;
                if (Near(y, Edges.Top)) near |= Edges.Top;
                if (Near(height - y, Edges.Bottom)) near |= Edges.Bottom;
            }
            if (near == edges && (near == Edges.None || now - edgesShown < 0.015)) return;
            edgesShown = now;
            ShowEdges(near);
        }

        // Slightly further to clear than to trigger, so the hint doesn't flicker.
        bool Near(double distance, Edges edge) { return distance < Settings.EdgeMargin + ((edges & edge) != 0 ? 1.5 : 0); }

        void ShowEdges(Edges value)
        {
            int x, y;
            output.GetCursor(out x, out y);
            output.ShowEdges(x, y, value);
            edges = value & ~Edges.PenLost;
        }

        // ---- circle menu ----

        void OpenMenu(int input, double now)
        {
            menuOpen = true;
            menuSticky = false;
            menuInput = input;
            menuSelected = -1;
            menuOpened = now;
            menuAnchored = penPresent;
            menuX = lastX; menuY = lastY;
            DrawMenu();
        }

        void DrawMenu()
        {
            int x, y;
            output.GetCursor(out x, out y);
            output.ShowMenu(x, y, menuSelected);
        }

        void TrackMenu(double x, double y)
        {
            if (!menuAnchored) { menuAnchored = true; menuX = x; menuY = y; return; }
            double dx = x - menuX, dy = y - menuY;
            int selected = -1, n = Settings.Menu.Count;
            if (dx * dx + dy * dy > 16) selected = ((int)Math.Round(Math.Atan2(dx, -dy) / (2 * Math.PI / n)) + n) % n;
            if (selected == menuSelected) return;
            menuSelected = selected;
            DrawMenu();
        }

        void CloseMenu(bool pick)
        {
            if (!menuOpen) return;
            menuOpen = false;
            output.HideMenu();
            if (!pick || menuSelected < 0 || menuSelected >= Settings.Menu.Count) return;
            if (MenuPicked != null) MenuPicked(menuSelected);
            string keys = Settings.Menu[menuSelected].Keys;
            if (ListenOnly || string.IsNullOrEmpty(keys)) return;
            output.Keys(keys, true);
            output.Keys(keys, false);
        }

        // ---- letting go ----

        /// <summary>Call regularly. Lets go of the pen's buttons once it has been lifted away.</summary>
        public void Tick(double now)
        {
            lock (Sync) if (penPresent && now - lastPenTime > PenTimeout) PenGone();
        }

        void PenGone()
        {
            if (!penPresent) return;
            penPresent = false;
            frozen = false;
            if (edges != Edges.None) { ShowEdges(edges | Edges.PenLost); edges = Edges.None; }
            for (int i = 0; i <= Inputs.Eraser; i++) Set(i, false, lastPenTime);
        }

        public void ReleaseAll()
        {
            lock (Sync)
            {
                CloseMenu(false);
                for (int i = 0; i < Inputs.Count; i++) Set(i, false, lastPenTime);
                if (edges != Edges.None) ShowEdges(Edges.None);
                penPresent = false;
                frozen = false;
            }
        }

        public void TogglePause()
        {
            ReleaseAll();
            Paused = !Paused;
            Request(Command.PauseChanged);
        }

        // ---- buttons ----

        void Set(int input, bool down, double now)
        {
            if (Pressed[input] == down) return;
            Pressed[input] = down;
            if (InputChanged != null) InputChanged(input, down);

            if (!down)
            {
                var held = active[input];
                active[input] = null;
                if (held != null) Perform(held, false, input, now);
                return;
            }
            if (menuOpen && menuSticky) { CloseMenu(true); return; }

            var b = Settings.Current.Get(input, layerHeld > 0);
            if (Paused && b.Action != Actions.Pause && b.Action != Actions.Layer) return;
            if (ListenOnly && (input != Inputs.Tip || MuteTip) && !(PracticeMenu && b.Action == Actions.Menu)) return;
            active[input] = b;
            Perform(b, true, input, now);
        }

        void Perform(Binding b, bool down, int input, double now)
        {
            switch (b.Action)
            {
                case Actions.LeftClick: Click("left", down, input, now); break;
                case Actions.RightClick: Click("right", down, input, now); break;
                case Actions.MiddleClick: Click("middle", down, input, now); break;
                case Actions.Back: Click("back", down, input, now); break;
                case Actions.Forward: Click("forward", down, input, now); break;
                case Actions.DoubleClick:
                    if (down) for (int i = 0; i < 2; i++) { output.Button("left", true); output.Button("left", false); }
                    break;
                case Actions.Scroll: scrolling = down; wheelRest = 0; break;
                case Actions.ScrollUp: if (down) output.Wheel(120); break;
                case Actions.ScrollDown: if (down) output.Wheel(-120); break;
                case Actions.Shortcut: if (!string.IsNullOrEmpty(b.Value)) output.Keys(b.Value, down); break;
                case Actions.HoldCtrl: output.Keys("Ctrl", down); break;
                case Actions.HoldShift: output.Keys("Shift", down); break;
                case Actions.HoldAlt: output.Keys("Alt", down); break;
                case Actions.Layer: layerHeld += down ? 1 : -1; break;
                case Actions.Precision: precision = down; break;
                case Actions.Menu:
                    if (down) { if (!menuOpen) OpenMenu(input, now); }
                    else if (menuOpen && input == menuInput)
                    {
                        if (menuSelected < 0 && now - menuOpened < 0.4) menuSticky = true;  // a quick click leaves it open
                        else CloseMenu(true);
                    }
                    break;
                case Actions.OpenFile: if (down && !string.IsNullOrEmpty(b.Value)) output.Open(b.Value); break;
                case Actions.SwitchMode:
                    if (down) { Settings.Current.Absolute = !Settings.Current.Absolute; Request(Command.ProfileChanged); }
                    break;
                case Actions.NextProfile:
                    if (down) { Settings.Active = (Settings.Active + 1) % Settings.Profiles.Count; Request(Command.ProfileChanged); }
                    break;
                case Actions.Pause: if (down) { Paused = !Paused; Request(Command.PauseChanged); } break;
                case Actions.OpenPanel: if (down) Request(Command.OpenPanel); break;
            }
        }

        void Click(string button, bool down, int input, double now)
        {
            // Pressing the pen nudges it. Hold the cursor still until it clearly moves.
            if (Inputs.IsOnPen(input) && Settings.Current.Steadiness > 0)
            {
                frozen = down;
                if (down) { anchorX = lastX; anchorY = lastY; }
                else holdUntil = now + 0.04;
            }
            output.Button(button, down);
        }

        void Request(Command command) { if (Requested != null) Requested(command); }
    }
}
