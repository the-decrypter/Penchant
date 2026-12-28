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
        void Turn(int x, int y);        // relative, the way a mouse reports it
        void WheelSide(int delta);
        bool CursorShown();
        void ShowHint(string text);     // a word beside the cursor. "" hides it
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
        const double Blink = 0.055;         // many pens let go for 25 to 50 ms whenever one of their buttons is pressed
        const double LostBlink = 0.075;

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

        // Touchpad mode
        enum Strip { None, Scroll, Zoom, Side, Volume }
        bool touching, touchIgnored, travelled, clickHeld, secondTouch, dragging, buttonUsed, settling, nudged, armed;
        Strip strip, stripHere;
        int touchInput;
        double touchStart, startX, startY, startCursorX, startCursorY, farthest, peak, speed, catchX, catchY, settleX, settleY;
        double liftedAt, clickUntil, tapTime = -10, goneAt, coast, coastAt, stripSpeed;

        readonly Dictionary<string, int> holding = new Dictionary<string, int>();
        bool untilLifted;       // the mode changed under a touch, so what's left of it means nothing

        // Game mode
        bool aiming, squeezed;
        double turnX, turnY;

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
                if (r.OutOfRange) { if (penPresent && goneAt == 0) goneAt = now; }    // RunTimers decides whether it's really gone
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
            bool arrived = !penPresent || dt > 0.1 || goneAt > 0;
            goneAt = 0;
            double before = lastPenTime;
            lastPenTime = now;
            penPresent = true;
            bool touchpad = (p.Touchpad || p.Game) && !p.Absolute && !focusOn;
            bool contact = pressure > (touching ? 0.1 : 0.4);
            if (touching && (arrived || !touchpad)) { if (!arrived) touchIgnored = untilLifted = true; LiftTouch(before); FinishLift(now); }
            if (arrived || touchpad && contact && !touching) { filterX.Reset(); filterY.Reset(); dt = 0.005; }
            dt = Math.Max(0.001, dt);

            double mx = x * width, my = y * height;
            double smoothing = focusOn ? Math.Min(35, p.Smoothing) : p.Smoothing;
            if (smoothing > 0)
            {
                double cutoff = 25 * Math.Pow(0.03, smoothing / 100);
                double quick = touchpad ? 0.25 : 0.08;      // a touchpad's own dead zone hides shake, so it can follow sooner
                mx = filterX.Next(mx, dt, cutoff, quick);
                my = filterY.Next(my, dt, cutoff, quick);
            }

            if (arrived)
            {
                int cx, cy;
                output.GetCursor(out cx, out cy);
                cursorX = cx; cursorY = cy;
                lastX = mx; lastY = my;
            }
            if (menuOpen) TrackMenu(mx, my);
            CheckEdges(!p.Absolute && !focusOn && (!touchpad || contact && strip == Strip.None && !aiming), x * width, y * height, width, height, now);

            // Buttons go before movement, so a click lands where the cursor already is.
            int tip = r.Eraser ? Inputs.Eraser : Inputs.Tip, other = r.Eraser ? Inputs.Tip : Inputs.Eraser;
            Set(other, false, now);
            for (int i = 0; i < 3; i++)
            {
                bool down = (r.PenButtons & (1 << i)) != 0;
                if (down != Pressed[Inputs.Pen1 + i]) nudged = true;
                Set(Inputs.Pen1 + i, down, now);
            }
            if (touchpad)
            {
                if (contact && !touching && liftedAt == 0) aiming = p.Game && !(p.GameMenus && output.CursorShown());
                if (aiming) Aim(p, contact, tip, mx, my, pressure, dt, width);
                else Touch(p, contact, tip, mx, my, pressure, dt, width, height, now);
                lastX = mx; lastY = my;
                return;
            }
            double needed = focusOn ? Math.Min(p.TipPressure, 5) : p.TipPressure;
            if (liftedAt > 0) FinishLift(now);
            if (untilLifted) { if (pressure > 0.1) { lastX = mx; lastY = my; return; } untilLifted = false; }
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

        GestureFit Fit()
        {
            GestureFit fit;
            return Settings.Gestures && Settings.Fits.TryGetValue(tablet.Name, out fit) ? fit : null;
        }

        /// <summary>How far a tap may slip, in mm. Quick taps land at an angle and slide a lot; slow ones hardly do.</summary>
        internal static double TapLimit(double seconds)
        {
            if (seconds <= 0.09) return 4.5;
            if (seconds <= 0.2) return 4.5 - (seconds - 0.09) / 0.11 * 3.5;
            return seconds <= TapTime ? 1.0 - (seconds - 0.2) / 0.1 * 0.3 : 0;
        }

        void Touch(Profile p, bool contact, int input, double x, double y, double pressure, double dt, double width, double height, double now)
        {
            if (!contact)
            {
                if (touching) LiftTouch(now);
                if (scrolling && !Paused && !menuOpen) ScrollBy(p, y - lastY);   // a held scroll button works in the air too
                return;
            }
            var fit = Fit();
            if (!touching)
            {
                touching = true;
                touchInput = input;
                coast = 0;
                Mark(input, true);
                if (liftedAt > 0) { liftedAt = 0; Settle(x, y); return; }    // the pen only blinked: same touch
                Begin(p, x, y, width, height, now, fit != null);
                return;
            }
            if (touchIgnored || Paused || menuOpen) { touchIgnored = true; return; }

            double dx = x - lastX, dy = y - lastY, fx = x - startX, fy = y - startY, far = Math.Sqrt(fx * fx + fy * fy), held = now - touchStart;
            farthest = Math.Max(farthest, far);
            peak = Math.Max(peak, pressure);
            speed += (Math.Sqrt(dx * dx + dy * dy) / dt - speed) * Math.Min(1, dt / 0.02);
            bool penButton = Pressed[Inputs.Pen1] || Pressed[Inputs.Pen2] || Pressed[Inputs.Pen3];
            buttonUsed |= penButton;
            if (scrolling) { travelled = true; ScrollBy(p, dy); return; }

            if (fit != null && fit.Hard > 0 && Settings.HardGrab && !dragging && !penButton && strip == Strip.None && held > TapTime && pressure >= fit.Hard && !ListenOnly)
            {
                Arm(false);
                Drag();
                travelled = true;
                Settle(x, y);
                output.ShowHint("Grabbed");
            }
            if (nudged) { nudged = false; Settle(x, y); }
            if (settling)
            {
                // Pressing a button or pressing harder pushes the pen sideways.
                if (Math.Abs(x - settleX) + Math.Abs(y - settleY) < 0.7) return;
                settling = false;
                travelled = true;
                return;
            }

            if (!travelled)
            {
                bool tapPossible = secondTouch ? far <= TapLimit(held) * p.TapForgive / 100 : held < 0.07 && far < 1.5;
                bool still = far < (stripHere != Strip.None ? 1.2 : fit != null && held > 0.2 ? 0.6 : 0.35);
                if (fit != null && Settings.HoldRight && !penButton && !secondTouch) Arm(still && held > fit.Hold && held < fit.Hold + 1.2);
                if (tapPossible || still) return;
                Arm(false);
                travelled = true;
                if (stripHere != Strip.None && !secondTouch && !penButton)
                {
                    bool along = stripHere == Strip.Side || stripHere == Strip.Volume ? Math.Abs(fx) > Math.Abs(fy) * 1.5 : Math.Abs(fy) > Math.Abs(fx) * 1.5;
                    if (along) { strip = stripHere; if (strip != Strip.Scroll) output.ShowHint(strip == Strip.Zoom ? "Zoom" : strip == Strip.Side ? "Sideways" : "Volume"); return; }
                }
                if (secondTouch)
                {
                    // A few pixels away, or Windows would take the press for a double-click and open or maximise things.
                    Place(cursorX + fx / far * 6, cursorY + fy / far * 6);
                    Drag();
                }
                // Hand back what was held while deciding, spread over a moment so it doesn't jump.
                catchX = fx; catchY = fy;
                dx = dy = 0;
                speed = far / Math.Max(0.01, held);
            }
            if (strip != Strip.None) { Slide(p, dx, dy, dt); return; }

            double share = Math.Min(1, dt / 0.03), cx = catchX * share, cy = catchY * share;
            catchX -= cx; catchY -= cy;
            double calm = Math.Min(1, p.Acceleration / 35), slow = 1 - 0.45 * calm * (1 - Math.Max(0, Math.Min(1, (speed - 4) / 26)));
            double boost = Math.Min(1, Math.Max(0, (speed - 30) / 220));
            double gain = p.Speed * slow * (1 + p.Acceleration / 100 * 1.8 * boost) * (precision ? 0.3 : 1);
            Place(cursorX + (dx + cx) * gain, cursorY + (dy + cy) * gain);

            if (p.EdgeGlide && (dragging || active[Inputs.Pen1] != null || active[Inputs.Pen2] != null))
            {
                double step = 500 * dt;
                int sideways = x < 3 ? -1 : x > width - 3 ? 1 : 0, upDown = y < 3 ? -1 : y > height - 3 ? 1 : 0;
                if (sideways != 0 || upDown != 0) Place(cursorX + sideways * step, cursorY + upDown * step);
            }
        }

        void Begin(Profile p, double x, double y, double width, double height, double now, bool gestures)
        {
            touchStart = now;
            startX = x; startY = y;
            farthest = peak = speed = catchX = catchY = stripSpeed = wheelRest = 0;
            travelled = dragging = settling = nudged = false;
            buttonUsed = Pressed[Inputs.Pen1] || Pressed[Inputs.Pen2] || Pressed[Inputs.Pen3];
            secondTouch = now - tapTime < p.TapDrag;
            strip = Strip.None;
            double band = Math.Min(10, width * 0.08);
            stripHere = p.EdgeScroll && x > width - band ? Strip.Scroll
                : !gestures ? Strip.None
                : Settings.ZoomEdge && x < band ? Strip.Zoom
                : Settings.SideEdge && y < band * 0.8 ? Strip.Side
                : Settings.VolumeEdge && y > height - band * 0.8 ? Strip.Volume : Strip.None;
            touchIgnored = Paused || menuOpen;
            if (menuOpen && menuSticky) CloseMenu(true);
            int cx, cy;
            output.GetCursor(out cx, out cy);
            if (cx != (int)Math.Round(cursorX) || cy != (int)Math.Round(cursorY)) { cursorX = cx; cursorY = cy; }
            startCursorX = cursorX; startCursorY = cursorY;
        }

        void Settle(double x, double y) { settling = true; nudged = false; settleX = x; settleY = y; }

        void Drag()
        {
            if (clickHeld) EndClick();
            dragging = true;
            Press("left", true);
        }

        void Arm(bool on)
        {
            if (armed == on) return;
            armed = on;
            output.ShowHint(on ? "Right click" : "");
        }

        /// <summary>Sliding along an edge.</summary>
        void Slide(Profile p, double dx, double dy, double dt)
        {
            if (ListenOnly) return;
            switch (strip)
            {
                case Strip.Scroll:
                    ScrollBy(p, dy);
                    stripSpeed += ((p.InvertScroll ? dy : -dy) * p.ScrollSpeed / dt - stripSpeed) * Math.Min(1, dt / 0.04);
                    break;
                case Strip.Zoom:
                    for (int n = Notches(-dy, 5); n != 0; n -= Math.Sign(n)) { output.Keys("Ctrl", true); output.Wheel(120 * Math.Sign(n)); output.Keys("Ctrl", false); }
                    break;
                case Strip.Side:
                    int whole = Notches(dx * p.ScrollSpeed, 1);
                    if (whole != 0) output.WheelSide(whole);
                    break;
                case Strip.Volume:
                    for (int n = Notches(dx, 3); n != 0; n -= Math.Sign(n)) { string key = n > 0 ? "VolumeUp" : "VolumeDown"; output.Keys(key, true); output.Keys(key, false); }
                    break;
            }
        }

        int Notches(double amount, double each)
        {
            wheelRest += amount;
            int n = (int)(wheelRest / each);
            wheelRest -= n * each;
            return n;
        }

        void LiftTouch(double now)
        {
            touching = false;
            Mark(touchInput, false);
            if (aiming) { Squeeze(false); return; }
            double held = now - touchStart;
            if (armed)
            {
                Arm(false);
                if (!ListenOnly) { Press("right", true); Press("right", false); }
                return;
            }
            // Under a hundredth of a second is the pen blinking, not a tap.
            bool tap = held > 0.009 && held <= TapTime && !dragging && !settling && strip == Strip.None && !touchIgnored && !buttonUsed && !scrolling && farthest <= TapLimit(held) * Settings.Current.TapForgive / 100;
            if (tap) Tap(now); else liftedAt = Math.Max(now, 1e-9);
        }

        /// <summary>The pen has stayed up long enough to be sure.</summary>
        void FinishLift(double now)
        {
            if (liftedAt == 0) return;
            liftedAt = 0;
            if (dragging) { dragging = false; Press("left", false); output.ShowHint(""); }
            if (strip == Strip.Scroll && Settings.Coast && Fit() != null && Math.Abs(stripSpeed) > 250) { coast = stripSpeed; coastAt = now; }
            if (strip != Strip.None && strip != Strip.Scroll) output.ShowHint("");
            strip = Strip.None;
        }

        void Tap(double now)
        {
            if (cursorX != startCursorX || cursorY != startCursorY) Place(startCursorX, startCursorY);     // click where the tap began
            if (clickHeld) EndClick();
            if (ListenOnly && MuteTip) return;
            var fit = Fit();
            var b = Settings.Current.Get(touchInput, layerHeld > 0);
            if (Settings.Current.Game) b = new Binding(Actions.LeftClick);      // in a game's menus
            if (fit != null && !ListenOnly)
            {
                Binding corner;
                if (Settings.Corners.TryGetValue(CornerAt(startX, startY), out corner) && corner.Action != Actions.None) b = corner;
                else if (Settings.HardRight && fit.Hard > 0 && peak >= fit.Hard && b.Action == Actions.LeftClick) b = new Binding(Actions.RightClick);
            }
            if (b.Action != Actions.LeftClick)
            {
                Perform(b, true, Inputs.WheelUp, now);
                Perform(b, false, Inputs.WheelUp, now);
                return;
            }
            tapTime = now;
            Press("left", true);
            clickHeld = true;
            clickUntil = now + 0.02;
        }

        string CornerAt(double x, double y)
        {
            const double size = 8;
            bool turned = Settings.Current.Rotation % 180 != 0;
            double width = turned ? tablet.Height : tablet.Width, height = turned ? tablet.Width : tablet.Height;
            string v = y < size ? "top" : y > height - size ? "bottom" : null, h = x < size ? "left" : x > width - size ? "right" : null;
            return v == null || h == null ? "" : v + h;
        }

        void EndClick() { clickHeld = false; Press("left", false); }

        // ---- game mode ----

        void Aim(Profile p, bool contact, int input, double x, double y, double pressure, double dt, double width)
        {
            if (!contact) { if (touching) LiftTouch(lastPenTime); return; }
            if (!touching) { touching = true; touchInput = input; Mark(input, true); return; }
            if (Paused || menuOpen) return;
            var rightButton = active[Inputs.Pen2];
            double counts = GameInfo.CountsPerMm(GameInfo.Find(p.GameName).Yaw * p.GameSens, p.GameTurn);
            counts *= (rightButton != null && rightButton.Action == Actions.RightClick ? p.GameAim / 100 : 1) * (precision ? 0.4 : 1);
            turnX += (x - lastX) * counts;
            turnY += (y - lastY) * counts;
            if (p.GameEdge && (x < 3 || x > width - 3)) turnX += (x < 3 ? -1 : 1) * 60 * counts * dt;
            int wx = (int)turnX, wy = (int)turnY;
            if (wx != 0 || wy != 0) { output.Turn(wx, wy); turnX -= wx; turnY -= wy; }
            if (p.GameSqueeze > 0) Squeeze(pressure >= p.GameSqueeze * (squeezed ? 0.8 : 1));
        }

        void Squeeze(bool on)
        {
            if (squeezed == on || on && ListenOnly) return;
            squeezed = on;
            Press("left", on);
        }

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
            if (!Settings.Current.Absolute && !Settings.Current.Game) list.Add(new MenuEntry(Settings.Current.Touchpad ? "Touchpad off" : "Touchpad on", new Binding(Actions.Touchpad)));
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
            if (goneAt > 0 && now - goneAt > LostBlink) PenGone(now);
            if (liftedAt > 0 && now - liftedAt > Blink) FinishLift(now);
            if (clickHeld && now >= clickUntil) EndClick();
            if (coast != 0)
            {
                double dt = Math.Min(0.1, now - coastAt);
                coastAt = now;
                wheelRest += coast * dt;
                coast *= Math.Exp(-dt / 0.35);
                int whole = (int)wheelRest;
                if (whole != 0) { output.Wheel(whole); wheelRest -= whole; }
                if (Math.Abs(coast) < 40) coast = 0;
            }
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
            goneAt = 0;
            bool lost = !Settings.Current.Touchpad || Settings.Current.Absolute;     // lifting off is normal on a touchpad
            if (touching) LiftTouch(lastPenTime);
            FinishLift(now);
            if (edges != Edges.None) { ShowEdges(lost ? edges | Edges.PenLost : Edges.None); edges = Edges.None; }
            for (int i = 0; i <= Inputs.Eraser; i++) Set(i, false, lastPenTime);
        }

        public void ReleaseAll()
        {
            lock (Sync)
            {
                CloseMenu(false);
                if (clickHeld) EndClick();
                Squeeze(false);
                if (touching) { touching = false; Mark(touchInput, false); }
                Arm(false);
                liftedAt = lastPenTime;
                coast = 0;
                FinishLift(lastPenTime);
                coast = goneAt = 0;
                tapTime = -10;
                aiming = false;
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
                    if (down) for (int i = 0; i < 2; i++) { Press("left", true); Press("left", false); }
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
                    if (down && !Settings.Current.Game) { Settings.Current.Absolute = false; Settings.Current.Touchpad = !Settings.Current.Touchpad; Request(Command.TouchpadChanged); }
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
            Press(button, down);
        }

        /// <summary>Two things can hold the left button at once, such as a drag and a pen button. It goes down with the first and up with the last.</summary>
        void Press(string button, bool down)
        {
            int held;
            holding.TryGetValue(button, out held);
            holding[button] = Math.Max(0, held + (down ? 1 : -1));
            if (down ? held == 0 : held == 1) output.Button(button, down);
        }

        void Request(Command command) { if (Requested != null) Requested(command); }
    }
}
