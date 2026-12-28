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
            Movement();
            Clicks();
            Buttons();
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
            r.Pen(50, 40).Pen(50, 40, 0, 1).Pen(50, 40).Pen(50, 40, 0, 2).Pen(50, 40);
            Same("pen buttons are left and right click", "left+ left- right+ right-", r.Out.Text);

            r = new Rig();
            r.Pen(50, 40, 0, 2).Wait(0.5);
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
            Check("advice: a light tap still registers", Advice.TipPressure(new[] { 10.0, 30, 25 }) == 4);
        }
    }
}
