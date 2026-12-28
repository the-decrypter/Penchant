using System;
using System.Collections.Generic;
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

    public enum Command { OpenPanel, ProfileChanged, PauseChanged, TouchpadChanged, Keyboard, ReadAloud }

    /// <summary>Turns tablet reports into mouse movement, clicks and shortcuts.</summary>
    public class Engine
    {
        const double PenTimeout = 0.15;     // seconds without a report before the pen counts as gone
        const double TapTime = 0.3;         // longer than this isn't a tap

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

        // Touchpad mode. A tap holds the button for a moment, so touching again in time turns it into a drag.
        bool touching, touchIgnored, travelled, inStrip, stripScroll, tapHeld, secondTouch, dragging;
        int touchInput;
        double touchStart, startX, startY, tapUntil;

        // Buttons that also have a double-press.
        readonly Binding[] pending = new Binding[Inputs.Count];
        readonly double[] pressedAt = new double[Inputs.Count];

        double clickTime = -10, clickX, clickY;
        bool focusOn;
        ScreenArea focus;
        int beforeFocusX, beforeFocusY;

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

        public Engine(IOutput output, Settings settings)
        {
            this.output = output;
            Settings = settings;
            MenuEntries = settings.Menu;
            for (int i = 0; i < pressedAt.Length; i++) pressedAt[i] = -10;
        }

        /// <summary>What the open circle menu offers: the user's own choices, or the modes.</summary>
        public List<MenuEntry> MenuEntries { get; private set; }

        /// <summary>While set, the whole tablet covers just this part of the screen and hovering works. Used by the keyboard.</summary>
        public void Focus(ScreenArea? area)
        {
            ReleaseAll();
            lock (Sync)
            {
                if (area.HasValue && !focusOn) output.GetCursor(out beforeFocusX, out beforeFocusY);
                if (!area.HasValue && focusOn) output.Move(beforeFocusX, beforeFocusY);
                focusOn = area.HasValue;
                if (focusOn) focus = area.Value;
            }
        }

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
                RunTimers(now);
                if (r.HasButtons)
                    for (int i = 0; i < Inputs.MaxButtons; i++) Set(Inputs.Button1 + i, (r.Buttons & (1u << i)) != 0, now);
                if (r.Wheel != 0)
                {
                    int input = r.Wheel > 0 ? Inputs.WheelUp : Inputs.WheelDown;
                    for (int i = Math.Min(5, Math.Abs(r.Wheel)); i > 0; i--) { Set(input, true, now); Set(input, false, now); }
                }
                if (r.OutOfRange) PenGone(now);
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
            bool touchpad = p.Touchpad && !p.Absolute && !focusOn;
            bool contact = pressure > (touching ? 0.1 : 0.4);
            if (touching && (arrived || !touchpad)) LiftTouch(lastPenTime, now);
            if (arrived || touchpad && contact && !touching) { filterX.Reset(); filterY.Reset(); dt = 0.005; }
            dt = Math.Max(0.001, dt);

            double mx = x * width, my = y * height;
            double smoothing = focusOn ? Math.Min(35, p.Smoothing) : p.Smoothing;
            if (smoothing > 0)
            {
                double cutoff = 25 * Math.Pow(0.03, smoothing / 100);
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
            CheckEdges(!p.Absolute && !focusOn && (!touchpad || contact), x * width, y * height, width, height, now);

            // Buttons go before movement, so a click lands where the cursor already is.
            int tip = r.Eraser ? Inputs.Eraser : Inputs.Tip, other = r.Eraser ? Inputs.Tip : Inputs.Eraser;
            Set(other, false, now);
            for (int i = 0; i < 3; i++) Set(Inputs.Pen1 + i, (r.PenButtons & (1 << i)) != 0, now);
            if (touchpad)
            {
                Touch(p, contact, tip, mx, my, dt, width, height, now);
                lastX = mx; lastY = my;
                return;
            }
            double needed = focusOn ? Math.Min(p.TipPressure, 5) : p.TipPressure;
            Set(tip, Pressed[tip] ? pressure > needed * 0.6 : pressure >= Math.Max(0.1, needed), now);

            p = Settings.Current;
            double dx = mx - lastX, dy = my - lastY;
            if (Paused || menuOpen) { lastX = mx; lastY = my; return; }
            if (frozen)
            {
                double fx = mx - anchorX, fy = my - anchorY;
                // Generous for a tap, less so once it's clearly a press, or drags would feel stuck.
                double slack = now - clickTime > 0.35 ? Math.Min(0.5, p.Steadiness) : p.Steadiness;
                if (fx * fx + fy * fy <= slack * slack) { lastX = mx; lastY = my; return; }
                frozen = false;
            }
            lastX = mx; lastY = my;

            if (scrolling)
            {
                ScrollBy(p, dy);
                return;
            }
            if (now < holdUntil) return;

            if (focusOn)
            {
                // The outer few millimetres are awkward to reach, so the middle 92% covers everything.
                double u = Math.Max(0, Math.Min(1, (mx / width - 0.04) / 0.92)), v = Math.Max(0, Math.Min(1, (my / height - 0.04) / 0.92));
                Place(focus.X + u * (focus.Width - 1), focus.Y + v * (focus.Height - 1));
            }
            else if (p.Absolute) MoveToSpot(p, mx / width, my / height, width / height);
            else if (!arrived) MoveBy(p, dx, dy, dt);
        }

        void MoveBy(Profile p, double dx, double dy, double dt)
        {
            double mmPerSecond = Math.Sqrt(dx * dx + dy * dy) / dt;
            double boost = Math.Min(1, Math.Max(0, (mmPerSecond - 30) / 220));
            double gain = p.Speed * (1 + p.Acceleration / 100 * 1.8 * boost) * (precision ? 0.3 : 1);
            Place(cursorX + dx * gain, cursorY + dy * gain);
        }

        void ScrollBy(Profile p, double dy)
        {
            wheelRest += (p.InvertScroll ? dy : -dy) * p.ScrollSpeed;
            int whole = (int)wheelRest;
            if (whole != 0) { output.Wheel(whole); wheelRest -= whole; }
        }

        // ---- touchpad mode ----

        void Touch(Profile p, bool contact, int input, double x, double y, double dt, double width, double height, double now)
        {
            if (!contact)
            {
                if (touching) LiftTouch(now, now);
                if (scrolling && !Paused && !menuOpen) ScrollBy(p, y - lastY);   // a held scroll button works in the air too
                return;
            }
            if (!touching)
            {
                touching = true;
                touchInput = input;
                touchStart = now;
                startX = x; startY = y;
                travelled = stripScroll = dragging = false;
                secondTouch = tapHeld;
                inStrip = p.EdgeScroll && x > width - Math.Min(10, width * 0.08);
                touchIgnored = Paused || menuOpen;
                wheelRest = 0;
                Mark(input, true);
                if (menuOpen && menuSticky) CloseMenu(true);
                int cx, cy;
                output.GetCursor(out cx, out cy);
                if (cx != (int)Math.Round(cursorX) || cy != (int)Math.Round(cursorY)) { cursorX = cx; cursorY = cy; }
                return;
            }
            if (touchIgnored || Paused || menuOpen) { touchIgnored = true; return; }

            double dx = x - lastX, dy = y - lastY, fx = x - startX, fy = y - startY;
            if (scrolling) { travelled = true; ScrollBy(p, dy); return; }
            if (!travelled)
            {
                double slack = Math.Max(0.5, Math.Min(0.9, p.Steadiness));
                if (fx * fx + fy * fy > slack * slack)
                {
                    travelled = true;
                    stripScroll = inStrip && !secondTouch && Math.Abs(fy) > Math.Abs(fx) * 1.5;
                }
                else if (now - touchStart < TapTime) return;     // may still be a tap, so keep the cursor where it is
            }
            if (secondTouch) dragging = true;
            if (stripScroll) { ScrollBy(p, dy); return; }
            MoveBy(p, dx, dy, dt);

            if (p.EdgeGlide && travelled && (dragging || active[Inputs.Pen1] != null || active[Inputs.Pen2] != null))
            {
                double step = 500 * dt;
                int sideways = x < 3 ? -1 : x > width - 3 ? 1 : 0, upDown = y < 3 ? -1 : y > height - 3 ? 1 : 0;
                if (sideways != 0 || upDown != 0) Place(cursorX + sideways * step, cursorY + upDown * step);
            }
        }

        void LiftTouch(double lifted, double now)
        {
            touching = false;
            Mark(touchInput, false);
            bool tap = !travelled && lifted - touchStart < TapTime && !touchIgnored;
            if (secondTouch)
            {
                if (tapHeld) EndTap();
                if (tap && !dragging) Tap(now);
            }
            else if (tap) Tap(now);
            secondTouch = dragging = false;
        }

        void Tap(double now)
        {
            if (ListenOnly && MuteTip) return;
            var b = Settings.Current.Get(touchInput, layerHeld > 0);
            if (b.Action != Actions.LeftClick)
            {
                Perform(b, true, Inputs.WheelUp, now);
                Perform(b, false, Inputs.WheelUp, now);
                return;
            }
            output.Button("left", true);
            tapHeld = true;
            tapUntil = now + Settings.Current.TapDrag;
        }

        void EndTap() { tapHeld = false; output.Button("left", false); }

        void Mark(int input, bool down)
        {
            if (Pressed[input] == down) return;
            Pressed[input] = down;
            if (InputChanged != null) InputChanged(input, down);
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

        void CheckEdges(bool tracking, double x, double y, double width, double height, double now)
        {
            var near = Edges.None;
            if (Settings.EdgeWarning && tracking && !Paused && !menuOpen)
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

        void OpenMenu(List<MenuEntry> entries, bool sticky, int input, double now)
        {
            MenuEntries = entries;
            menuOpen = true;
            menuSticky = sticky;
            menuInput = input;
            menuSelected = -1;
            menuOpened = now;
            menuAnchored = penPresent;
            menuX = lastX; menuY = lastY;
            DrawMenu();
        }

        /// <summary>Every profile, plus switches that belong with them.</summary>
        List<MenuEntry> Modes()
        {
            var list = new List<MenuEntry>();
            for (int i = 0; i < Settings.Profiles.Count && i < 8; i++)
                list.Add(new MenuEntry((i == Settings.Active ? "\u2713 " : "") + Settings.Profiles[i].Name, new Binding(Actions.UseProfile, i.ToString())));
            if (!Settings.Current.Absolute) list.Add(new MenuEntry(Settings.Current.Touchpad ? "Touchpad off" : "Touchpad on", new Binding(Actions.Touchpad)));
            list.Add(new MenuEntry("Keyboard", new Binding(Actions.Keyboard)));
            return list;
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
            int selected = -1, n = MenuEntries.Count;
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
            if (!pick || menuSelected < 0 || menuSelected >= MenuEntries.Count) return;
            if (MenuPicked != null) MenuPicked(menuSelected);
            if (ListenOnly) return;
            var picked = MenuEntries[menuSelected];
            var b = new Binding(picked.Action, picked.Keys);
            Perform(b, true, Inputs.WheelUp, lastPenTime);
            Perform(b, false, Inputs.WheelUp, lastPenTime);
        }

        // ---- letting go ----

        /// <summary>Call regularly. Lets go of the pen's buttons once it has been lifted away.</summary>
        public void Tick(double now)
        {
            lock (Sync)
            {
                if (penPresent && now - lastPenTime > PenTimeout) PenGone(now);
                RunTimers(now);
            }
        }

        void RunTimers(double now)
        {
            if (tapHeld && !touching && now >= tapUntil) EndTap();
            for (int i = 0; i < pending.Length; i++)
            {
                var b = pending[i];
                if (b == null) continue;
                // Held down: it's a normal press. Let go: wait to see whether a second one follows.
                if (now - pressedAt[i] < (Pressed[i] ? Math.Min(0.25, Settings.DoublePress) : Settings.DoublePress)) continue;
                pending[i] = null;
                Perform(b, true, i, now);
                if (Pressed[i]) active[i] = b; else Perform(b, false, i, now);
            }
        }

        void PenGone(double now)
        {
            if (!penPresent) return;
            penPresent = false;
            frozen = false;
            bool lost = !touching;      // lifting off is normal on a touchpad; flying off the side isn't
            if (touching) LiftTouch(lastPenTime, now);
            if (edges != Edges.None) { ShowEdges(lost ? edges | Edges.PenLost : Edges.None); edges = Edges.None; }
            for (int i = 0; i <= Inputs.Eraser; i++) Set(i, false, lastPenTime);
        }

        public void ReleaseAll()
        {
            lock (Sync)
            {
                CloseMenu(false);
                if (tapHeld) EndTap();
                if (touching) { touching = false; Mark(touchInput, false); }
                Array.Clear(pending, 0, pending.Length);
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
                if (pending[input] != null) return;      // RunTimers finishes it
                var held = active[input];
                active[input] = null;
                if (held != null) Perform(held, false, input, now);
                return;
            }
            if (menuOpen && menuSticky) { CloseMenu(true); return; }

            var b = Settings.Current.Get(input, layerHeld > 0);
            if (Paused && b.Action != Actions.Pause && b.Action != Actions.Layer) return;
            if (ListenOnly && (input != Inputs.Tip || MuteTip) && !(PracticeMenu && b.Action == Actions.Menu)) return;

            Binding twice;
            if (layerHeld == 0 && !Paused && !ListenOnly && Settings.Current.Double.TryGetValue(Inputs.Key(input), out twice) && twice.Action != Actions.None)
            {
                if (now - pressedAt[input] < Settings.DoublePress)
                {
                    pressedAt[input] = -10;
                    pending[input] = null;
                    b = twice;
                }
                else
                {
                    pressedAt[input] = now;
                    // A left click can go out right away: a second press then opens the keyboard on the box just clicked.
                    // Anything else waits, or a double-press would do both.
                    if (b.Action != Actions.LeftClick) { pending[input] = b; return; }
                }
            }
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
                    if (down) { if (!menuOpen) OpenMenu(Settings.Menu, false, input, now); }
                    else if (menuOpen && input == menuInput)
                    {
                        if (menuSelected < 0 && now - menuOpened < 0.4) menuSticky = true;  // a quick click leaves it open
                        else CloseMenu(true);
                    }
                    break;
                case Actions.Modes: if (down) OpenMenu(Modes(), true, -1, now); break;
                case Actions.UseProfile:
                    int chosen;
                    if (down && int.TryParse(b.Value, out chosen) && chosen < Settings.Profiles.Count) { Settings.Active = chosen; Request(Command.ProfileChanged); }
                    break;
                case Actions.Touchpad:
                    if (down) { Settings.Current.Absolute = false; Settings.Current.Touchpad = !Settings.Current.Touchpad; Request(Command.TouchpadChanged); }
                    break;
                case Actions.Keyboard: if (down) Request(Command.Keyboard); break;
                case Actions.Dictate: output.Keys("Win+H", down); break;
                case Actions.ReadAloud: if (down) Request(Command.ReadAloud); break;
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
            if (Inputs.IsOnPen(input) && button == "left" && down)
            {
                // The second half of a double-click lands where the first one did, or Windows would see two single clicks.
                double off = Math.Abs(cursorX - clickX) + Math.Abs(cursorY - clickY);
                if (now - clickTime < 0.5 && off > 0 && off < 40) Place(clickX, clickY);
                clickTime = now; clickX = cursorX; clickY = cursorY;
            }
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
