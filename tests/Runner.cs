using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Penchant.Core;
using Penchant.Tablets;
using Penchant.Update;
using Penchant.Windows;

namespace Penchant.Tests
{
    /// <summary>Records what the engine would have done, so nothing touches the real mouse.</summary>
    class FakeOutput : IOutput
    {
        public readonly List<string> Log = new List<string>();
        public int X = 500, Y = 500, Selected = -1;
        public bool MenuOpen;
        public Edges Edges;
        public string Text { get { return string.Join(" ", Log); } }

        public void Move(int x, int y) { X = x; Y = y; }
        public void GetCursor(out int x, out int y) { x = X; y = Y; }
        public void Button(string b, bool down) { Log.Add(b + (down ? "+" : "-")); }
        public void Wheel(int d) { Log.Add("wheel" + Math.Sign(d)); }
        public void Keys(string k, bool down) { Log.Add(k + (down ? "+" : "-")); }
        public void Open(string path) { Log.Add("open " + path); }
        public ScreenArea Screen(int monitor) { return new ScreenArea(0, 0, 1920, 1080); }
        public void ShowMenu(int x, int y, int selected) { MenuOpen = true; Selected = selected; }
        public void HideMenu() { MenuOpen = false; }
        public void ShowEdges(int x, int y, Edges edges) { Edges = edges; }
        public int TurnedX, TurnedY;
        public bool Cursor = true;
        public string Hint = "";
        public void Turn(int x, int y) { TurnedX += x; TurnedY += y; }
        public void WheelSide(int d) { Log.Add("side" + Math.Sign(d)); }
        public bool CursorShown() { return Cursor; }
        public void ShowHint(string text) { Hint = text; }
    }

    /// <summary>An engine with a VK430 plugged in, and shorthand for using it.</summary>
    class Rig
    {
        public readonly FakeOutput Out = new FakeOutput();
        public readonly Settings Settings = Settings.Default();
        public readonly Engine Engine;
        readonly Decoder decoder = new Decoder("VeikkReportParser");
        double time = 1;

        public Rig()
        {
            Settings.Current.Touchpad = false;
            Settings.Current.Smoothing = 0;
            Settings.Current.Acceleration = 0;
            Settings.Current.Speed = 10;
            Engine = new Engine(Out, Settings);
            Engine.SetTablet(TabletModel.All.Single(t => t.Name == "VEIKK VK430"));
        }

        public Rig Wait(double seconds) { time += seconds; Engine.Tick(time); return this; }

        public Rig Pen(double mmX, double mmY, int pressure = 0, int penButtons = 0)
        {
            int x = (int)(mmX / 101.6 * 50800), y = (int)(mmY / 76.2 * 31750);
            return Send(9, 0x41, 0xA0 | penButtons << 1, x & 255, x >> 8 & 255, x >> 16, y & 255, y >> 8 & 255, y >> 16, pressure & 255, pressure >> 8, 0, 0);
        }

        /// <summary>A quick tap, sliding a little the way real ones do.</summary>
        public Rig Tap(double x, double y, int pressure = 500, double slip = 0.2, int reports = 8)
        {
            Pen(x, y);
            for (int i = 0; i < reports; i++) Pen(x + slip * i / (reports - 1), y, pressure);
            return Pen(x + slip, y);
        }

        public Rig Slide(double x, double y, double toX, double toY, int steps = 20, int pressure = 800, int penButtons = 0)
        {
            for (int i = 0; i <= steps; i++) Pen(x + (toX - x) * i / steps, y + (toY - y) * i / steps, pressure, penButtons);
            return this;
        }

        /// <summary>What a VK430 says when it loses the pen, which it does for 45 ms around every press of a pen button.</summary>
        public Rig Gone() { return Send(9, 0x41, 0xC0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0); }

        public Rig Button(int number, bool down) { return Send(9, 0x42, 1, down ? 1 : 0, 1 << number - 1, 0, 0, 0, 0, 0, 0, 0, 0); }

        Rig Send(params int[] bytes)
        {
            TabletReport r;
            time += 0.005;
            if (decoder.Decode(bytes.Select(b => (byte)b).ToArray(), bytes.Length, out r)) Engine.Process(r, time);
            return this;
        }
    }

    static class Runner
    {
        static int failures, checks;

        static void Check(string what, bool ok)
        {
            checks++;
            if (ok) return;
            failures++;
            Console.WriteLine("FAILED  " + what);
        }

        static void Same(string what, string expected, string actual) { Check(what + ": expected \"" + expected + "\", got \"" + actual + "\"", expected == actual); }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--screens") { Screens.Save(args[1]); return 0; }
            if (args.Length == 2 && args[0] == "--replay") { Replay(args[1]); return 0; }
            if (args.Length == 1 && args[0] == "--live") return Live.Run();
            Movement();
            Clicks();
            Buttons();
            Touchpad();
            DoublePresses();
            Blinks();
            Gestures();
            GameMode();
            Range();
            Modes();
            Focus();
            CircleMenu();
            EdgeHints();
            Tutorial();
            Decoding();
            Matching();
            Storage();
            Updates();
            Measuring();
            Console.WriteLine(failures == 0 ? checks + " checks passed" : failures + " of " + checks + " checks failed");
            return failures;
        }

        static bool About(double a, double b, double within = 2) { return Math.Abs(a - b) <= within; }

        static void Movement()
        {
            var r = new Rig();
            r.Pen(20, 20);
            Check("the pen arriving doesn't move the cursor", r.Out.X == 500 && r.Out.Y == 500);
            r.Pen(30, 20);
            Check("10 mm at speed 10 is 100 pixels", About(r.Out.X, 600) && About(r.Out.Y, 500));
            r.Wait(0.5).Pen(80, 60);
            Check("lifting and landing elsewhere doesn't jump", About(r.Out.X, 600));

            r.Settings.Active = 2;
            r.Settings.Current.Smoothing = 0;
            r.Pen(50.8, 38.1);
            Check("tablet mode: centre is centre", About(r.Out.X, 960) && About(r.Out.Y, 540));
            r.Pen(0, 0);
            Check("tablet mode: corner is corner", r.Out.X == 0 && r.Out.Y == 0);
            r.Settings.Current.Rotation = 180;
            r.Pen(0, 0);
            Check("tablet mode: turned around", r.Out.X == 1919 && r.Out.Y == 1079);

            var s = new Rig();
            s.Settings.Current.Smoothing = 60;
            s.Pen(50, 40);
            for (int i = 0; i < 100; i++) s.Pen(50 + (i % 2 == 0 ? 0.1 : -0.1), 40);
            Check("smoothing holds a shaky pen still", About(s.Out.X, 500, 1));
        }

        static void Clicks()
        {
            var r = new Rig();
            r.Pen(50, 40).Pen(50, 40, 2000).Pen(50.4, 40.2, 2000);
            Check("a slip during a tap doesn't drag", r.Out.Text == "left+" && r.Out.X == 500);
            r.Pen(55, 40, 2000);
            Check("moving on does drag", r.Out.X > 520);
            r.Pen(55, 40);
            Same("lifting lets go", "left+ left-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40).Pen(50, 40, 0, 1).Pen(50, 40).Pen(50, 40, 0, 2).Pen(50, 40).Wait(0.4);
            Same("pen buttons are left and right click", "left+ left- right+ right-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40, 0, 2).Wait(0.5).Wait(0.5);
            Same("a pen button is let go when the pen leaves", "right+ right-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40).Pen(50, 40, 12000);
            Check("finer pressure than listed is noticed", r.Out.Text == "left+" && r.Engine.Pressed[Inputs.Tip]);
        }

        static void Buttons()
        {
            var r = new Rig();
            r.Button(2, true).Button(2, false);
            Same("button 2 undoes", "Ctrl+Z+ Ctrl+Z-", r.Out.Text);

            r = new Rig();
            r.Button(1, true).Button(2, true).Button(1, false).Button(2, false);
            Same("Tablet Control gives button 2 its second job, whichever is let go first", "Ctrl+Y+ Ctrl+Y-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40).Button(3, true).Pen(50, 30).Button(3, false);
            Check("holding the scroll button scrolls instead of moving", r.Out.Text == "wheel1" && r.Out.Y == 500);

            r = new Rig();
            r.Engine.TogglePause();
            r.Pen(50, 40).Pen(60, 40, 3000).Button(2, true).Button(2, false);
            Check("nothing happens while paused", r.Out.Text == "" && r.Out.X == 500);
        }

        static Rig TouchRig()
        {
            var r = new Rig();
            r.Settings.Current.Touchpad = true;
            return r;
        }

        static void Touchpad()
        {
            var r = TouchRig();
            r.Pen(20, 20).Pen(60, 20);
            Check("touchpad: hovering doesn't move the cursor", r.Out.X == 500);
            r.Slide(50, 40, 70, 40);
            Check("touching does", About(r.Out.X, 700, 12) && r.Out.Text == "");
            int x = r.Out.X;
            r.Pen(70, 40).Pen(20, 60).Wait(0.1).Pen(20, 60).Pen(20, 60, 800).Pen(20.2, 60, 800);
            Check("lifting and touching elsewhere carries on from the same place", r.Out.X == x);
            r.Slide(20.2, 60, 30, 60);
            Check("and keeps working after a lift", r.Out.X > x + 60);

            r = TouchRig();
            r.Tap(50, 40);
            Same("a tap presses straight away", "left+", r.Out.Text);
            r.Wait(0.03);
            Check("and lets go at once, without moving", r.Out.Text == "left+ left-" && r.Out.X == 500);

            foreach (var slip in new[] { new[] { 1.4, 13 }, new[] { 2.7, 14 }, new[] { 3.1, 14 }, new[] { 4.4, 15 } })
            {
                r = TouchRig();
                r.Tap(50, 40, 6000, slip[0], (int)slip[1]).Wait(0.1);
                Check("a tap that slips " + slip[0] + " mm still clicks, where it began", r.Out.Text == "left+ left-" && r.Out.X == 500);
            }
            r = TouchRig();
            r.Slide(50, 40, 54, 40, 40).Pen(54, 40).Wait(0.1);
            Check("a short slow slide moves instead", r.Out.Text == "" && r.Out.X > 520);

            r = TouchRig();
            r.Tap(50, 40).Wait(0.1).Tap(51, 40.5, 500, 1.2, 14).Wait(0.3);
            Check("two taps are a double-click on one spot", r.Out.Text == "left+ left- left+ left-" && r.Out.X == 500 && r.Out.Y == 500);

            r = TouchRig();
            r.Tap(50, 40).Wait(0.1).Slide(50, 40, 70, 40);
            Check("tap, then touch and slide, drags", r.Out.Text == "left+ left- left+" && r.Out.X > 600);
            r.Pen(70, 40).Pen(70, 40).Pen(70, 40, 500).Pen(70, 40, 500);
            Same("a blink doesn't drop it", "left+ left- left+", r.Out.Text);
            r.Pen(70, 40).Wait(0.1);
            Same("lifting does", "left+ left- left+ left-", r.Out.Text);

            r = TouchRig();
            r.Pen(50, 40, 800);
            for (int i = 0; i < 80; i++) r.Pen(50, 40, 800);
            r.Pen(50, 40).Wait(0.3);
            Same("resting the pen isn't a tap", "", r.Out.Text);

            r = TouchRig();
            r.Pen(98, 30, 800);
            for (int i = 1; i <= 20; i++) r.Pen(98, 30 + i, 800);
            Check("sliding down the right edge scrolls", r.Out.Text.StartsWith("wheel-1") && r.Out.Y == 500);

            r = TouchRig();
            r.Pen(90, 40, 800, 1);
            for (int i = 1; i <= 10; i++) r.Pen(90 + i, 40, 800, 1);
            x = r.Out.X;
            for (int i = 0; i < 40; i++) r.Pen(100, 40, 800, 1);
            Check("a drag keeps going at the edge of the tablet", r.Out.X > x + 60 && r.Out.Text == "left+");

            r = TouchRig();
            r.Tap(50, 40);
            r.Engine.ReleaseAll();
            r.Tap(50, 40).Wait(0.1).Slide(50, 40, 60, 40);
            r.Engine.ReleaseAll();
            Same("nothing stays pressed", "left+ left- left+ left- left+ left-", r.Out.Text);

            r = new Rig();
            r.Settings.Current.Steadiness = 0;
            r.Pen(50, 40).Pen(50, 40, 2000).Pen(50, 40).Wait(0.05).Pen(51.5, 40).Pen(51.5, 40, 2000);
            Check("hover mode: a double-click lands on one spot too", r.Out.X == 500);
        }

        static void DoublePresses()
        {
            var seen = new List<Command>();
            var r = new Rig();
            r.Engine.Requested += seen.Add;
            r.Pen(50, 40, 0, 2).Pen(50, 40).Wait(0.1).Pen(50, 40, 0, 2).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.4);
            Check("pressing pen button 2 twice opens the keyboard, and nothing else", r.Out.Text == "" && seen.SequenceEqual(new[] { Command.Keyboard }));

            seen.Clear();
            r = new Rig();
            r.Engine.Requested += seen.Add;
            r.Pen(50, 40, 0, 1).Pen(50, 40).Wait(0.1).Pen(50, 40, 0, 1).Pen(50, 40);
            Check("pen button 1 twice is a double-click", r.Out.Text == "left+ left- left+ left-" && seen.Count == 0);
            r = new Rig();
            r.Settings.Current.Double["pen1"] = new Binding(Actions.Keyboard);
            r.Engine.Requested += seen.Add;
            r.Pen(50, 40, 0, 1).Pen(50, 40).Wait(0.1).Pen(50, 40, 0, 1).Pen(50, 40);
            Check("unless it's given the keyboard: then it clicks first", r.Out.Text == "left+ left-" && seen.SequenceEqual(new[] { Command.Keyboard }));

            seen.Clear();
            r = new Rig();
            r.Engine.Requested += seen.Add;
            r.Pen(50, 40, 0, 2);
            for (int i = 0; i < 60; i++) r.Pen(50, 40, 0, 2);
            Same("holding pen button 2 holds the right button", "right+", r.Out.Text);
            r.Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40, 0, 2).Pen(50, 40).Wait(0.4);
            Check("two slow presses are two clicks", r.Out.Text == "right+ right- right+ right-" && seen.Count == 0);
        }

        static void Blinks()
        {
            var seen = new List<Command>();
            var r = TouchRig();
            r.Engine.Requested += seen.Add;
            r.Slide(40, 40, 50, 40).Pen(50, 40).Pen(50, 40).Pen(50, 40, 0, 1);
            int x = r.Out.X;
            r.Slide(50.3, 40, 60, 40, 20, 800, 1);
            Check("pressing pen button 1 while sliding turns into a drag", r.Out.Text == "left+" && r.Out.X > x + 60);
            r.Pen(60, 40).Gone().Wait(0.03).Pen(61, 40).Wait(0.1).Pen(61, 40);
            Same("and letting go of it ends it", "left+ left-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40).Pen(50, 40, 0, 1).Gone().Wait(0.034).Pen(54, 40, 0, 1);
            Check("hover mode: losing the pen for a moment neither lets go nor jumps", r.Out.Text == "left+" && r.Out.X == 500);
            r.Gone().Wait(0.1);
            Same("losing it for longer lets go", "left+ left-", r.Out.Text);
        }

        static Rig GestureRig()
        {
            var r = TouchRig();
            r.Settings.Gestures = true;
            r.Settings.Fits["VEIKK VK430"] = new GestureFit { Hard = 60 };
            return r;
        }

        static void Gestures()
        {
            var r = GestureRig();
            r.Tap(50, 40, 2000).Wait(0.5).Tap(50, 40, 7000).Wait(0.1);
            Same("a normal tap is a left click, a hard one a right click", "left+ left- right+ right-", r.Out.Text);

            r = GestureRig();
            for (int i = 0; i < 110; i++) r.Pen(50, 40, 1000);
            Check("holding still says what will happen", r.Out.Hint == "Right click" && r.Out.Text == "");
            r.Pen(50, 40);
            Check("and lifting does it", r.Out.Text == "right+ right-" && r.Out.Hint == "");

            r = GestureRig();
            for (int i = 0; i < 110; i++) r.Pen(50, 40, 1000);
            r.Slide(50, 40, 60, 40).Pen(60, 40).Wait(0.1);
            Check("moving on cancels it", r.Out.Text == "" && r.Out.X > 550);

            r = GestureRig();
            r.Slide(3, 50, 3, 30);
            Check("sliding up the left edge zooms in", r.Out.Text.StartsWith("Ctrl+ wheel1 Ctrl-") && r.Out.Hint == "Zoom" && r.Out.X == 500);
            r = GestureRig();
            r.Slide(30, 3, 60, 3);
            Check("sliding along the top scrolls sideways", r.Out.Text.StartsWith("side1") && r.Out.X == 500);

            r = GestureRig();
            r.Slide(98, 60, 98, 20).Pen(98, 20).Wait(0.06);
            int before = r.Out.Log.Count;
            r.Wait(0.05).Wait(0.05);
            Check("scrolling glides on after lifting", r.Out.Log.Count > before);

            r = GestureRig();
            r.Slide(40, 40, 60, 40, 80, 2000).Slide(60, 40, 62, 40, 4, 7000).Slide(62, 40, 70, 40, 20, 7000);
            Same("pressing hard while sliding grabs", "left+", r.Out.Text);
            r.Pen(70, 40).Wait(0.1);
            Same("lifting lets go", "left+ left-", r.Out.Text);

            r = GestureRig();
            r.Settings.Corners["topleft"] = new Binding(Actions.Back);
            r.Tap(4, 4);
            Same("tapping a corner does its own thing", "back+ back-", r.Out.Text);

            r = GestureRig();
            r.Settings.Fits.Clear();
            r.Slide(3, 50, 3, 30).Pen(3, 30).Wait(0.6).Tap(50, 40, 7000).Wait(0.1);
            Same("none of it happens without the setup", "left+ left-", r.Out.Text);

            Check("the setup finds the line between soft and hard", Penchant.Ui.GestureSetup.Learn(new[] { 20.0, 40 }, new[] { 30.0, 45, 50 }, new[] { 85.0, 95, 99 }).Hard > 55);
            Check("and gives up when they're alike", Penchant.Ui.GestureSetup.Learn(new[] { 20.0, 60 }, new[] { 50.0, 60 }, new[] { 55.0, 62 }).Hard == 0);
        }

        static Rig GameRig()
        {
            var r = new Rig();
            r.Settings.Profiles.Add(Penchant.Core.Settings.GameProfile());
            r.Settings.Active = r.Settings.Profiles.Count - 1;
            r.Settings.Current.Smoothing = 0;
            r.Settings.Current.GameTurn = 10;
            r.Settings.Current.GameSens = 10;       // Fortnite: 0.05555 degrees a count, 6481 counts a turn
            r.Out.Cursor = false;
            return r;
        }

        static void GameMode()
        {
            var r = GameRig();
            r.Slide(30, 40, 55, 40);
            Check("a quarter of the turn distance is a quarter turn", About(r.Out.TurnedX, 1620, 8) && r.Out.TurnedY == 0 && r.Out.X == 500);
            r.Pen(55, 40).Pen(30, 40);
            Check("lifted, nothing turns", About(r.Out.TurnedX, 1620, 8));
            r.Pen(30, 40, 0, 1).Pen(30, 40);
            Same("pen button 1 shoots straight away", "left+ left-", r.Out.Text);

            r = GameRig();
            r.Settings.Current.GameSqueeze = 60;
            r.Slide(30, 40, 40, 40, 10, 2000).Slide(40, 40, 45, 40, 5, 6000).Slide(45, 40, 46, 40, 5, 2000);
            Check("squeezing shoots while aiming carries on", r.Out.Text == "left+ left-" && r.Out.TurnedX > 1000);

            r = GameRig();
            r.Out.Cursor = true;
            r.Slide(30, 40, 50, 40).Pen(50, 40).Wait(0.3).Tap(50, 40).Wait(0.1);
            Check("while the game shows a cursor, it's a touchpad", r.Out.TurnedX == 0 && r.Out.X > 600 && r.Out.Text == "left+ left-");
        }

        static void Range()
        {
            var a = new AimRange(Drill.Flick, 60, 1);
            a.Shoot();
            Check("shooting at nothing is a miss", a.Shots == 1 && a.Hits == 0);
            a.Step(0.3);
            a.Turn(a.Targets[0].Yaw, a.Targets[0].Pitch);
            Check("aiming at a target hits it, and another appears", a.Shoot() && a.Hits == 1 && a.Aimed() == null && About(a.AverageTime, 0.3, 0.001));
            var t = new AimRange(Drill.Tracking, 10, 2);
            for (int i = 0; i < 1010; i++) { t.Turn(t.Targets[0].Yaw - t.Yaw, t.Targets[0].Pitch - t.Pitch); t.Step(0.01); }
            Check("following perfectly scores full marks", t.Over && t.Accuracy > 0.99);
            var e = new AimRange(Drill.Edit, 60, 3);
            Action<int> look = tile => { double u = (tile % 3 - 1) * AimRange.TileSize, v = (1 - tile / 3) * AimRange.TileSize, turn = Math.Atan2(u, AimRange.WallDistance); e.Turn(e.WallYaw + turn * 180 / Math.PI - e.Yaw, Math.Atan2(v * Math.Cos(turn), AimRange.WallDistance) * 180 / Math.PI - e.Pitch); };
            var wanted = e.Wanted.ToList();
            look(wanted[0]);
            Check("looking at a tile finds it", e.Tile() == wanted[0]);
            e.Shoot();
            foreach (int tile in wanted) look(tile);
            Check("dragging across the marked tiles completes the edit", e.Release() && e.Hits == 1 && e.Picked.Count == 0);
            e.Shoot();
            e.Turn(180, 0);
            Check("the wrong tiles don't", !e.Release() && e.Hits == 1);
            Check("the best speed can lie between the ones tried", Penchant.Ui.Trainer.Pick(new[] { 0.72, 1, 1.4 }, new[] { 100.0, 140, 130 }) > 1 && Penchant.Ui.Trainer.Pick(new[] { 0.72, 1, 1.4 }, new[] { 150.0, 140, 100 }) < 0.9);
        }

        /// <summary>Tests.exe --replay log.txt   runs recorded reports ("time step device bytes") through the engine and prints what comes out.</summary>
        static void Replay(string file)
        {
            foreach (bool gestures in new[] { false, true })
            {
                var output = new FakeOutput();
                var settings = Penchant.Core.Settings.Default();
                settings.Gestures = gestures;
                settings.Fits["VEIKK VK430 V2"] = new GestureFit { Hard = 72 };
                var engine = new Engine(output, settings);
                engine.SetTablet(TabletModel.All.Single(t => t.Name == "VEIKK VK430 V2"));
                var seen = new List<string>();
                engine.Requested += c => seen.Add(c.ToString());
                var decoder = new Decoder("VeikkReportParser");
                string step = "";
                double last = 0;
                int contacts = 0, startX = 0, startY = 0;
                Action finish = () => { if (step != "" && step != "wait") Console.WriteLine("{0,-12} touches {1,-3} cursor {2,5},{3,5}   {4}  {5}", step, contacts, output.X - startX, output.Y - startY, output.Log.Count > 40 ? output.Log.Count + " events: " + string.Join(" ", output.Log.Take(24)) : output.Text, string.Join(" ", seen)); output.Log.Clear(); seen.Clear(); contacts = 0; startX = output.X; startY = output.Y; };
                engine.InputChanged += (i, down) => { if (i == Inputs.Tip && down) contacts++; };
                Console.WriteLine(gestures ? "--- with gestures" : "--- touchpad mode");
                foreach (string line in File.ReadLines(file))
                {
                    var part = line.Split(' ');
                    double time;
                    if (part.Length < 4 || part[0] == "#" || !double.TryParse(part[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out time)) continue;
                    if (part[1] != step) { finish(); step = part[1]; output.X = output.Y = 500; startX = startY = 500; }
                    for (double t = Math.Max(last + 0.02, time - 0.5); t < time; t += 0.02) engine.Tick(t);
                    last = time;
                    var bytes = part[3].Split('-').Where(b => b != "").Select(b => Convert.ToByte(b, 16)).ToArray();
                    TabletReport r;
                    if (bytes.Length == 13 && decoder.Decode(bytes, bytes.Length, out r)) engine.Process(r, time);
                }
                finish();
            }
        }

        static void Modes()
        {
            var r = TouchRig();
            r.Pen(50, 40).Button(4, true).Pen(44, 34).Button(4, false);
            Check("Modes opens a second ring", r.Out.MenuOpen && r.Engine.MenuEntries.Any(m => m.Label == "osu!") && r.Out.Text == "");
            r.Pen(44, 26).Tap(44, 26);
            Check("up is the first profile", !r.Out.MenuOpen && r.Settings.Active == 0);

            r = TouchRig();
            r.Pen(50, 40).Button(4, true).Pen(44, 34).Button(4, false);
            int wanted = r.Engine.MenuEntries.FindIndex(m => m.Label == "Touchpad off"), n = r.Engine.MenuEntries.Count;
            double angle = wanted * 2 * Math.PI / n;
            double x = 44 + Math.Sin(angle) * 9, y = 34 - Math.Cos(angle) * 9;
            r.Pen(x, y).Tap(x, y).Wait(0.3);
            Check("touchpad mode can be turned off there", !r.Settings.Current.Touchpad && r.Out.Text == "");

            var old = new Settings { Version = 10 };
            old.Profiles.Add(new Profile().With("pen1", new Binding(Actions.LeftClick), null));
            old.Menu = new List<MenuEntry> { new MenuEntry("Copy", "Ctrl+C"), new MenuEntry("Mine", "F9"), new MenuEntry("Enter", "Enter") };
            old.Repair();
            Check("settings from 1.0 gain the new features and keep the rest", old.Current.Touchpad && old.Current.Double.Count == 1 && old.Menu[1].Keys == "F9" && old.Menu[2].Action == Actions.Modes);
        }

        static void Focus()
        {
            var r = TouchRig();
            r.Engine.Focus(new ScreenArea(400, 700, 1000, 300));
            r.Pen(50.8, 38.1);
            Check("the tablet becomes the keyboard", About(r.Out.X, 900) && About(r.Out.Y, 850));
            r.Pen(0, 0);
            Check("corner to corner", r.Out.X == 400 && r.Out.Y == 700);
            r.Pen(0, 0, 900).Pen(0, 0);
            Same("tapping presses a key", "left+ left-", r.Out.Text);
            r.Engine.Focus(null);
            Check("and the cursor goes back where it was", r.Out.X == 500 && r.Out.Y == 500);
        }

        static void CircleMenu()
        {
            var r = new Rig();
            r.Pen(50, 40).Button(4, true).Pen(58, 40);
            Check("moving right points at the right-hand choice, and the cursor waits", r.Out.MenuOpen && r.Out.Selected == 2 && r.Out.X == 500);
            r.Pen(50, 32).Button(4, false);
            Check("letting go picks the top choice", !r.Out.MenuOpen && r.Out.Text == "Ctrl+C+ Ctrl+C-");

            r = new Rig();
            r.Pen(50, 40).Button(4, true).Button(4, false);
            Check("a quick click keeps it open", r.Out.MenuOpen);
            r.Pen(50, 48).Pen(50, 48, 2000).Pen(50, 48);
            Check("a tap then picks, and doesn't also click", !r.Out.MenuOpen && r.Out.Text == "Ctrl+A+ Ctrl+A-");

            r = new Rig();
            r.Pen(50, 40).Button(4, true).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Pen(50, 40).Wait(0.1).Button(4, false);
            Check("letting go in the middle cancels", !r.Out.MenuOpen && r.Out.Text == "");

            r = new Rig();
            r.Settings.Menu.RemoveRange(4, 4);
            r.Pen(50, 40).Button(4, true).Pen(58, 40);
            Check("a four-way menu points right correctly", r.Out.Selected == 1);
        }

        static void EdgeHints()
        {
            var r = new Rig();
            r.Pen(3, 40);
            Check("near the left edge", r.Out.Edges == Edges.Left);
            r.Wait(0.5);
            Check("and off it", r.Out.Edges == (Edges.Left | Edges.PenLost));
            r.Pen(50, 40).Pen(100, 74);
            Check("in a corner", r.Out.Edges == (Edges.Right | Edges.Bottom));
            r.Settings.EdgeWarning = false;
            r.Pen(100, 74);
            Check("turned off", r.Out.Edges == Edges.None);
        }

        static void Tutorial()
        {
            var r = new Rig();
            var seen = new List<int>();
            int picked = -1;
            r.Engine.InputChanged += (i, down) => { if (down) seen.Add(i); };
            r.Engine.MenuPicked += i => picked = i;
            r.Engine.ListenOnly = true;
            r.Pen(50, 40).Button(2, true).Button(2, false).Pen(50, 40, 0, 2).Pen(50, 40);
            Check("buttons are noticed but do nothing", r.Out.Text == "" && seen.SequenceEqual(new[] { Inputs.Button1 + 1, Inputs.Pen2 }));
            r.Engine.MuteTip = true;
            r.Pen(50, 40, 2000).Pen(50, 40);
            Check("taps being measured don't click", r.Out.Text == "");
            r.Engine.MuteTip = false;
            r.Pen(50, 40, 2000).Pen(50, 40);
            Same("other taps do", "left+ left-", r.Out.Text);
            r.Out.Log.Clear();
            r.Engine.PracticeMenu = true;
            r.Button(4, true).Pen(50, 30).Button(4, false);
            Check("the menu can be practised without sending anything", picked == 0 && r.Out.Text == "");
        }

        static TabletReport Decode(string format, params int[] bytes)
        {
            TabletReport r;
            new Decoder(format).Decode(bytes.Select(b => (byte)b).ToArray(), bytes.Length, out r);
            return r;
        }

        static void Decoding()
        {
            var unsupported = TabletModel.All.SelectMany(t => t.Ids).Select(i => i.Format).Where(f => !Decoder.Supports(f)).Distinct();
            Same("every format in tablets.json can be read", "", string.Join(", ", unsupported));

            var r = Decode("XP_PenReportParser", 2, 0xA3, 0x10, 0x27, 0x20, 0x4E, 0xE8, 0x03, 5, 0xFB);
            Check("XP-Pen pen", r.HasPen && r.X == 10000 && r.Y == 20000 && r.Pressure == 1000 && r.PenButtons == 1 && r.TiltX == 5 && r.TiltY == -5);
            r = Decode("XP_PenReportParser", 2, 0xF0, 4, 0, 0, 0, 0, 1, 0, 0);
            Check("XP-Pen buttons and dial", r.HasButtons && r.Buttons == 4 && r.Wheel == 1);
            Check("XP-Pen out of range", Decode("XP_PenReportParser", 2, 0xC0, 0, 0, 0, 0, 0, 0, 0, 0).OutOfRange);
            r = Decode("GianoReportParser", 8, 0x81, 0, 0, 1, 0, 2, 0, 1, 0, 10, 20);
            Check("Huion 17-bit position", r.X == 65536 && r.Y == 1 && r.Pressure == 2 && r.TiltX == -10);
            r = Decode("UCLogicReportParser", 8, 0xE0, 1, 1, 0, 1, 0, 0);
            Check("UC-Logic buttons", r.HasButtons && r.Buttons == 256);
            r = Decode("IntuosV2ReportParser", 0x10, 0x23, 1, 0, 1, 2, 0, 0, 0xFF, 0x0F, 0, 0, 0, 0, 0, 0, 0);
            Check("Wacom Intuos Pro (2017) pen", r.X == 65537 && r.Y == 2 && r.Pressure == 4095 && r.PenButtons == 1);
            r = Decode("IntuosV1ReportParser", 2, 0xE0, 0x01, 0x00, 0x02, 0x00, 0x80, 0x40, 0x40, 3);
            Check("Wacom Intuos 5 pen", r.X == 513 && r.Y == 1025 && r.Pressure == 1026);
            var shifted = Decode("WacomDriverIntuosV1ReportParser", 0, 2, 0xE0, 0x01, 0x00, 0x02, 0x00, 0x80, 0x40, 0x40, 3);
            Check("the same through Wacom's driver", shifted.X == r.X && shifted.Pressure == r.Pressure);

            // Rubbish must never crash the reader.
            var random = new Random(1);
            foreach (string format in TabletModel.All.SelectMany(t => t.Ids).Select(i => i.Format).Distinct())
            {
                var decoder = new Decoder(format);
                for (int i = 0; i < 3000; i++)
                {
                    var noise = new byte[random.Next(1, 64)];
                    random.NextBytes(noise);
                    noise[0] = new byte[] { 1, 2, 3, 0x0C, 0x10, 0x11, 0x1E, noise[0] }[i % 8];
                    TabletReport ignored;
                    try { decoder.Decode(noise, noise.Length, out ignored); }
                    catch (Exception ex) { Check(format + " fails on " + BitConverter.ToString(noise) + ": " + ex.Message, false); break; }
                }
            }
        }

        static void Matching()
        {
            var vk430 = new HidInterface { Path = @"\\?\hid#vid_2feb&pid_0009&mi_02", Vid = 0x2FEB, Pid = 9, In = 13, Out = 9 };
            var other = new HidInterface { Path = @"\\?\hid#vid_2feb&pid_0009&mi_01", Vid = 0x2FEB, Pid = 9, In = 10, Out = 0 };
            var both = new List<HidInterface> { other, vk430 };
            var m = TabletService.Find(both, TabletModel.All, (d, i) => i == 23 ? "2022/3/21" : null);
            Check("finds the VK430 on the right interface", m != null && m.Model.Name == "VEIKK VK430" && m.Device == vk430);
            m = TabletService.Find(both, TabletModel.All, (d, i) => i == 23 ? "2025/9/16" : null);
            Check("tells the V2 apart by its firmware", m != null && m.Model.Name == "VEIKK VK430 V2");
            m = TabletService.Find(both, TabletModel.All, (d, i) => i == 23 ? "2031/1/1" : null);
            Check("accepts firmware nobody has listed yet", m != null && m.Model.Name.StartsWith("VEIKK VK430"));
            Check("ignores a keyboard", TabletService.Find(new List<HidInterface> { new HidInterface { Path = "vid_046d", Vid = 0x046D, Pid = 0xC31C, In = 9 } }, TabletModel.All, (d, i) => "") == null);

            // Huion reuses one USB ID for many models, so a guess there could be wrong.
            var huion = TabletModel.All.SelectMany(t => t.Ids).First(i => i.Vid == 0x256C && i.Pid == 0x006D);
            var unknown = new HidInterface { Path = "vid_256c&pid_006d&mi_00", Vid = 0x256C, Pid = 0x006D, In = huion.In ?? 0, Out = huion.Out ?? 0 };
            Check("doesn't guess between models", TabletService.Find(new List<HidInterface> { unknown }, TabletModel.All, (d, i) => "something new") == null);
        }

        static void Storage()
        {
            string folder = Path.Combine(Path.GetTempPath(), "penchant-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var store = new SettingsStore(folder);
                var s = store.Load();
                Check("first run starts with defaults", !store.FoundExisting && s.Profiles.Count == 3);
                s.Profiles[0].Speed = 77;
                s.Profiles[0].Normal["button2"] = Binding.Key("F13");
                store.Save(s);
                s.Profiles[0].Name = "Renamed";
                store.Save(s);
                var again = new SettingsStore(folder);
                s = again.Load();
                Check("settings come back", again.FoundExisting && s.Profiles[0].Speed == 77 && s.Profiles[0].Name == "Renamed" && s.Profiles[0].Get(Inputs.Button1 + 1, false).Value == "F13");
                File.WriteAllText(again.FilePath, "{ half a fi");
                s = new SettingsStore(folder).Load();
                Check("a damaged file falls back to the previous save", s.Profiles[0].Speed == 77);
            }
            finally { Directory.Delete(folder, true); }

            Check("shortcuts are understood", new[] { "Ctrl+Shift+Z", "Win+D", "`", "F5", "VolumeUp", "Alt+Tab" }.All(k => InputSender.Parse(k) != null));
            Check("nonsense isn't", InputSender.Parse("Ctrl+Banana") == null && InputSender.Parse("") == null);
            var all = Settings.Default();
            Check("every default action exists", all.Profiles.SelectMany(p => p.Normal.Values.Concat(p.Layer.Values)).All(b => Actions.All.Contains(b.Action) && (b.Action != Actions.Shortcut || InputSender.Parse(b.Value) != null)));
        }

        static string ReleaseJson(string tag, string url, string digest)
        {
            return "{\"tag_name\":\"" + tag + "\",\"html_url\":\"x\",\"assets\":[{\"browser_download_url\":\"" + url + "\",\"digest\":\"" + digest + "\"}]}";
        }

        static void Updates()
        {
            var updater = new Updater(Path.Combine(Path.GetTempPath(), "Penchant test"));
            string locked = Path.GetTempFileName();
            updater.PretendReady(locked);
            using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None)) updater.Install();
            Check("an update the antivirus is holding is given up on, without a crash", updater.Ready == null && updater.Status.Contains("blocked"));
            File.Delete(locked);

            string url = "https://github.com/" + Updater.Repository + "/releases/download/v9.1.0/Penchant-Setup.exe", digest = "sha256:" + new string('a', 64);
            var r = Updater.Parse(ReleaseJson("v9.1.0", url, digest));
            Check("a release is read", r != null && r.Version == new Version(9, 1, 0) && r.Url == url);
            Check("an installer from anywhere else is refused", Updater.Parse(ReleaseJson("v9.1.0", "https://example.com/Penchant-Setup.exe", digest)) == null);
            Check("an installer without a checksum is refused", Updater.Parse(ReleaseJson("v9.1.0", url, "")) == null);
            Check("an odd version is refused", Updater.Parse(ReleaseJson("nightly", url, digest)) == null);

            string file = Path.GetTempFileName();
            File.WriteAllText(file, "abc");
            Check("checksums are checked", Updater.Matches(file, "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD") && !Updater.Matches(file, new string('a', 64)));
            File.Delete(file);
        }

        static void Measuring()
        {
            var stats = new SignalStats(100, 75);
            var random = new Random(2);
            for (int i = 0; i < 400; i++) stats.Add(new Sample { Time = i * 0.005, X = 50 + random.NextDouble() * 0.2, Y = 40, Pressure = 20, RawPressure = 1600 + i });
            Check("report rate", About(stats.Rate, 200, 5));
            Check("shake", stats.Shake > 0.02 && stats.Shake < 0.12);
            Check("no dropouts in a clean signal", stats.Dropouts == 0 && stats.CoveredCells == 1);
            stats.Add(new Sample { Time = 400 * 0.005 + 0.05, X = 50, Y = 40 });
            Check("a gap is a dropout", stats.Dropouts == 1);

            Check("advice: speed", Advice.Speed(new[] { 60.0, 70, 80 }, 1920) == 25);
            Check("advice: shaky hands get more smoothing", Advice.Smoothing(0.3) > Advice.Smoothing(0.05) && Advice.Smoothing(9) <= 65);
            Check("advice: drag time covers the slowest double-tap", Advice.TapDrag(new[] { 0.12, 0.2 }) == 0.3);

            var typing = new Typing();
            typing.Type("tomo");
            Check("words are finished", typing.Suggest(3).Contains("tomorrow"));
            typing.Forget();
            typing.Type("Tha");
            Check("with the capital kept", typing.Suggest(4).Count > 0 && typing.Suggest(4).All(w => w.StartsWith("Tha")));
            typing.Type("t. ");
            Check("a sentence starts with a capital", typing.WantsCapital && typing.Word == "");
            typing.Type("O");
            Check("only its first letter", !typing.WantsCapital);
            Check("advice: a light tap still registers", Advice.TipPressure(new[] { 10.0, 30, 25 }) == 4);
        }
    }
}
