using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>
    /// A small 3D shooting range. It runs as its own process and reads the mouse the way games do (raw input),
    /// so what feels right here feels right in a game.
    /// </summary>
    class Trainer : Window
    {
        public class Round { public Drill Drill; public double Seconds, Gain = 1; public string Label; public bool Counts = true; public double Score; }

        const double Fov = 80, Far = 20;

        readonly double degreesPerCount;
        readonly bool finding;
        readonly Viewport3D view = new Viewport3D { ClipToBounds = true, IsHitTestVisible = false };
        readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = Fov, UpDirection = new Vector3D(0, 1, 0), LookDirection = new Vector3D(0, 0, -1) };
        readonly List<TranslateTransform3D> places = new List<TranslateTransform3D>();
        readonly List<ScaleTransform3D> sizes = new List<ScaleTransform3D>();
        readonly Model3DGroup targets = new Model3DGroup();
        readonly TextBlock score = Hud(26), time = Hud(26), detail = Hud(16), hint = Hud(15);
        readonly Grid menu = new Grid();
        readonly Canvas cross = new Canvas { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Dictionary<Drill, double> best = new Dictionary<Drill, double>();
        readonly Queue<Round> queue = new Queue<Round>();
        readonly List<Round> finished = new List<Round>();

        AimRange range;
        Round round;
        double last, readyUntil, flash = -1;
        bool zoomed, playing;

        /// <summary>After finding a sensitivity: how much to change it by. 0 when cancelled.</summary>
        public double BestGain { get; private set; }

        public Trainer(double degreesPerCount, bool finding)
        {
            this.degreesPerCount = degreesPerCount;
            this.finding = finding;
            Title = "Penchant aim trainer";
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            ResizeMode = ResizeMode.NoResize;
            Background = new LinearGradientBrush(Color.FromRgb(120, 168, 190), Color.FromRgb(214, 226, 226), 90);
            SetResourceReference(FontFamilyProperty, "Text");
            view.Camera = camera;
            BuildRoom();

            foreach (var line in new[] { new Rect(-1, -11, 2, 7), new Rect(-1, 4, 2, 7), new Rect(-11, -1, 7, 2), new Rect(4, -1, 7, 2), new Rect(-1, -1, 2, 2) })
            {
                var r = new Rectangle { Width = line.Width, Height = line.Height, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), StrokeThickness = 0.4 };
                Canvas.SetLeft(r, line.X);
                Canvas.SetTop(r, line.Y);
                cross.Children.Add(r);
            }

            var top = new Grid { Margin = new Thickness(36, 26, 36, 0), VerticalAlignment = VerticalAlignment.Top };
            time.HorizontalAlignment = HorizontalAlignment.Center;
            detail.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(score);
            top.Children.Add(time);
            top.Children.Add(detail);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.VerticalAlignment = VerticalAlignment.Bottom;
            hint.Margin = new Thickness(0, 0, 0, 30);
            hint.Text = "Esc to stop.  Hold right click to zoom.";
            var root = new Grid { Background = Background };
            foreach (UIElement e in new UIElement[] { view, cross, top, hint, menu }) root.Children.Add(e);
            Content = root;

            PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; if (playing) Stop(); else Close(); } };
            Deactivated += delegate { if (playing) Stop(); };
            Closed += delegate { Capture(false); };
            CompositionTarget.Rendering += delegate { Frame(); };
            if (finding) ShowFinder(); else ShowMenu();
        }

        static TextBlock Hud(double size) { return new TextBlock { FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(28, 48, 58)) }; }

        // ---- the room ----

        void BuildRoom()
        {
            var scene = new Model3DGroup();
            scene.Children.Add(new AmbientLight(Color.FromRgb(120, 124, 130)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(170, 165, 155), new Vector3D(-0.4, -1, -0.6)));
            var floor = Tiles(Color.FromRgb(108, 128, 134), Color.FromRgb(118, 138, 144), 12);
            var wall = Tiles(Color.FromRgb(176, 190, 192), Color.FromRgb(184, 198, 200), 8);
            const double w = 26, h = 9, d = 26, y = -6.6;
            scene.Children.Add(Quad(new Point3D(-w, y, d), new Point3D(w, y, d), new Point3D(w, y, -d), new Point3D(-w, y, -d), floor));
            scene.Children.Add(Quad(new Point3D(-w, y, -d), new Point3D(w, y, -d), new Point3D(w, h, -d), new Point3D(-w, h, -d), wall));
            scene.Children.Add(Quad(new Point3D(-w, y, d), new Point3D(-w, y, -d), new Point3D(-w, h, -d), new Point3D(-w, h, d), wall));
            scene.Children.Add(Quad(new Point3D(w, y, -d), new Point3D(w, y, d), new Point3D(w, h, d), new Point3D(w, h, -d), wall));
            scene.Children.Add(Quad(new Point3D(w, y, d), new Point3D(-w, y, d), new Point3D(-w, h, d), new Point3D(w, h, d), wall));
            scene.Children.Add(targets);
            view.Children.Add(new ModelVisual3D { Content = scene });
        }

        static Material Tiles(Color a, Color b, int count)
        {
            var g = new DrawingGroup();
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(a), null, new RectangleGeometry(new Rect(0, 0, 2, 2))));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(b), null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 1, 1)), new RectangleGeometry(new Rect(1, 1, 1, 1)) } }));
            return new DiffuseMaterial(new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1.0 / count, 1.0 / count) });
        }

        static GeometryModel3D Quad(Point3D a, Point3D b, Point3D c, Point3D d, Material m)
        {
            var mesh = new MeshGeometry3D { Positions = { a, b, c, d }, TriangleIndices = { 0, 1, 2, 0, 2, 3 }, TextureCoordinates = { new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0) } };
            return new GeometryModel3D(mesh, m) { BackMaterial = m };
        }

        static MeshGeometry3D Ball()
        {
            var mesh = new MeshGeometry3D();
            const int around = 28, up = 16;
            for (int i = 0; i <= up; i++)
                for (int j = 0; j <= around; j++)
                {
                    double a = Math.PI * i / up, b = 2 * Math.PI * j / around;
                    var p = new Vector3D(Math.Sin(a) * Math.Cos(b), Math.Cos(a), Math.Sin(a) * Math.Sin(b));
                    mesh.Positions.Add((Point3D)p);
                    mesh.Normals.Add(p);
                    if (i == up || j == around) continue;
                    int n = i * (around + 1) + j;
                    foreach (int k in new[] { n, n + 1, n + around + 1, n + 1, n + around + 2, n + around + 1 }) mesh.TriangleIndices.Add(k);
                }
            mesh.Freeze();
            return mesh;
        }

        static readonly MeshGeometry3D Sphere = Ball();

        void MakeTargets(int count)
        {
            targets.Children.Clear();
            places.Clear();
            sizes.Clear();
            var paint = new MaterialGroup { Children = { new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(226, 92, 60))), new SpecularMaterial(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 30) } };
            for (int i = 0; i < count; i++)
            {
                var place = new TranslateTransform3D();
                var size = new ScaleTransform3D(1, 1, 1);
                targets.Children.Add(new GeometryModel3D(Sphere, paint) { BackMaterial = paint, Transform = new Transform3DGroup { Children = { size, place } } });
                places.Add(place);
                sizes.Add(size);
            }
        }

        readonly List<GeometryModel3D> tiles = new List<GeometryModel3D>();
        readonly AxisAngleRotation3D wallTurn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        static readonly Material Plain = Paint(222, 226, 222), Marked = Paint(74, 144, 214), Chosen = Paint(38, 70, 110), Wrong = Paint(196, 74, 60);

        static Material Paint(byte r, byte g, byte b) { return new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(r, g, b))); }

        void MakeWall()
        {
            tiles.Clear();
            for (int i = 0; i < 9; i++)
            {
                const double size = AimRange.TileSize, gap = 0.08, z = -AimRange.WallDistance;
                double x = (i % 3 - 1.5) * size + gap, y = (1.5 - i / 3) * size - gap, x2 = x + size - gap * 2, y2 = y - size + gap * 2;
                var tile = Quad(new Point3D(x, y2, z), new Point3D(x2, y2, z), new Point3D(x2, y, z), new Point3D(x, y, z), Plain);
                tile.Transform = new RotateTransform3D(wallTurn);
                tiles.Add(tile);
                targets.Children.Add(tile);
            }
        }

        static Vector3D Direction(double yaw, double pitch)
        {
            double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
            return new Vector3D(Math.Sin(y) * Math.Cos(p), Math.Sin(p), -Math.Cos(y) * Math.Cos(p));
        }

        // ---- menus ----

        void Panel(string title, string text, params UIElement[] rows)
        {
            menu.Children.Clear();
            var heading = Kit.Text(title, 26, "Fg", true);
            var note = Kit.Text(text, 14, "FgDim");
            note.Margin = new Thickness(0, 6, 0, 16);
            var stack = Kit.Stack(heading, note);
            foreach (var r in rows) if (r != null) stack.Children.Add(r);
            var card = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(30, 26, 30, 24), Width = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = stack };
            card.SetResourceReference(Border.BackgroundProperty, "Back");
            menu.Children.Add(card);
            menu.Visibility = Visibility.Visible;
            score.Text = time.Text = detail.Text = "";
            cross.Visibility = hint.Visibility = Visibility.Collapsed;
        }

        void ShowMenu()
        {
            Panel("Aim trainer", "One minute each. Your game sensitivity applies here too.",
                Pick(Drill.Flick, "Flick", "One target at a time, anywhere. Fast and precise"),
                Pick(Drill.Tracking, "Tracking", "Stay on a target that keeps changing direction. No clicking"),
                Pick(Drill.Switching, "Switching", "Three moving targets. Hit one, find the next"),
                Pick(Drill.Peek, "Peek", "Targets show for just over a second. Miss the window and it counts"),
                Pick(Drill.Edit, "Edit practice", "Hold click, drag across the blue tiles, let go"),
                Kit.Buttons(Kit.Button("Close", Close)));
        }

        UIElement Pick(Drill drill, string name, string text)
        {
            double top;
            return Kit.Link(null, name, best.TryGetValue(drill, out top) ? text + ".  Best: " + top : text, () => { queue.Clear(); finished.Clear(); queue.Enqueue(new Round { Drill = drill, Seconds = 60, Label = name }); Next(); });
        }

        void ShowFinder()
        {
            Panel("Find your sensitivity", "A warm-up, then three speeds in random order, about a minute and a half in total. You aren't told which is which. Hit as many targets as you can, and the speed you do best with wins.",
                Kit.Buttons(Kit.Button("Start", StartFinding, true), Kit.Button("Not now", Close)));
        }

        void StartFinding()
        {
            queue.Clear();
            finished.Clear();
            queue.Enqueue(new Round { Drill = Drill.Flick, Seconds = 12, Label = "Warm-up", Counts = false });
            var order = new[] { 0.72, 1, 1.4 }.OrderBy(g => Guid.NewGuid()).ToList();
            for (int i = 0; i < 3; i++)
            {
                queue.Enqueue(new Round { Drill = Drill.Flick, Seconds = 16, Gain = order[i], Label = "Round " + (i + 1) + " of 3" });
                queue.Enqueue(new Round { Drill = Drill.Tracking, Seconds = 9, Gain = order[i], Label = "Round " + (i + 1) + " of 3" });
            }
            Next();
        }

        void ShowResult()
        {
            if (finding)
            {
                var totals = finished.Where(r => r.Counts).GroupBy(r => r.Gain).OrderBy(g => g.Key).Select(g => new { Gain = g.Key, Score = g.Sum(r => r.Score) }).ToList();
                double pick = Pick(totals.Select(t => t.Gain).ToArray(), totals.Select(t => t.Score).ToArray());
                BestGain = pick;
                string[] names = { "Slower", "Current", "Faster" };
                Panel("Your best speed", pick == 1 ? "What you have now suits you best." : pick < 1 ? "You aim better a little slower." : "You aim better a little faster.",
                    Kit.Card(totals.Select((t, i) => (UIElement)Kit.Row(names[i], null, Kit.Text(t.Score.ToString("0"), 15, "Fg", Math.Abs(t.Gain - totals.OrderByDescending(x => x.Score).First().Gain) < 0.001))).ToArray()),
                    Kit.Buttons(Kit.Button("Use it", Close, true), Kit.Button("Try again", StartFinding), Kit.Button("Keep the old one", () => { BestGain = 0; Close(); })));
                return;
            }
            var r2 = finished.Last();
            double before;
            bool record = !best.TryGetValue(r2.Drill, out before) || r2.Score > before;
            if (record) best[r2.Drill] = r2.Score;
            Panel(r2.Label + ": " + r2.Score, (record && before > 0 ? "New best. " : before > 0 ? "Best: " + best[r2.Drill] + ". " : "") + Describe(),
                Kit.Buttons(Kit.Button("Again", () => { queue.Enqueue(new Round { Drill = r2.Drill, Seconds = 60, Label = r2.Label }); Next(); }, true), Kit.Button("Other drills", ShowMenu), Kit.Button("Close", Close)));
        }

        /// <summary>The peak of a curve through the three scores, so the answer can lie between the speeds that were tried.</summary>
        internal static double Pick(double[] gains, double[] scores)
        {
            if (gains.Length < 3) return 1;
            double[] x = gains.Select(g => Math.Log(g)).ToArray();
            double d1 = (scores[1] - scores[0]) / (x[1] - x[0]), d2 = (scores[2] - scores[1]) / (x[2] - x[1]), bend = (d2 - d1) / (x[2] - x[0]);
            double top = bend < 0 ? (x[0] + x[1]) / 2 - d1 / (2 * bend) : x[Array.IndexOf(scores, scores.Max())];
            return Math.Round(Math.Exp(Math.Max(x[0], Math.Min(x[2], top))), 2);
        }

        string Describe()
        {
            if (range.Drill == Drill.Tracking) return (range.Accuracy * 100).ToString("0") + "% of the time on target.";
            return range.Hits + " hits, " + (range.Accuracy * 100).ToString("0") + "% accurate, " + (range.AverageTime * 1000).ToString("0") + " ms per target.";
        }

        // ---- playing ----

        void Next()
        {
            if (queue.Count == 0) { playing = false; Capture(false); ShowResult(); return; }
            round = queue.Dequeue();
            range = new AimRange(round.Drill, round.Seconds, Environment.TickCount);
            MakeTargets(range.Targets.Count);
            if (range.Drill == Drill.Edit) MakeWall();
            menu.Visibility = Visibility.Collapsed;
            cross.Visibility = hint.Visibility = Visibility.Visible;
            readyUntil = clock.Elapsed.TotalSeconds + 1.6;
            last = clock.Elapsed.TotalSeconds;
            playing = true;
            Capture(true);
        }

        void Stop()
        {
            playing = false;
            queue.Clear();
            Capture(false);
            targets.Children.Clear();
            if (finding) ShowFinder(); else ShowMenu();
        }

        void Capture(bool on)
        {
            Cursor = on ? Cursors.None : Cursors.Arrow;
            var box = new ClipBox();
            if (on)
            {
                var c = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
                box.Left = (int)c.X - 60; box.Right = (int)c.X + 60; box.Top = (int)c.Y - 60; box.Bottom = (int)c.Y + 60;
                ClipCursor(ref box);
            }
            else ClipCursor(IntPtr.Zero);
        }

        void Frame()
        {
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.05, now - last);
            last = now;
            if (range == null || !playing) return;
            Frames++;
            if (now >= readyUntil) range.Step(dt);
            if (range.Over)
            {
                round.Score = range.Score;
                finished.Add(round);
                Next();
                return;
            }
            Draw();
            score.Text = round.Counts && !finding ? "Score " + range.Score : round.Label;
            time.Text = now < readyUntil ? "Get ready" : Math.Ceiling(range.Length - range.Clock).ToString();
            detail.Text = (range.Accuracy * 100).ToString("0") + "%";
            cross.Opacity = now - flash < 0.09 ? 0.45 : 1;
        }

        void Draw()
        {
            camera.LookDirection = Direction(range.Yaw, range.Pitch);
            camera.FieldOfView = zoomed ? Fov * 0.6 : Fov;
            if (range.Drill == Drill.Edit)
            {
                wallTurn.Angle = -range.WallYaw;
                for (int i = 0; i < tiles.Count; i++)
                {
                    bool wanted = range.Wanted.Contains(i), picked = range.Picked.Contains(i);
                    var m = picked ? wanted ? Chosen : Wrong : wanted ? Marked : Plain;
                    if (tiles[i].Material != m) tiles[i].Material = tiles[i].BackMaterial = m;
                }
            }
            for (int i = 0; i < range.Targets.Count && i < places.Count; i++)
            {
                var t = range.Targets[i];
                var at = Direction(t.Yaw, t.Pitch) * Far;
                places[i].OffsetX = at.X; places[i].OffsetY = at.Y; places[i].OffsetZ = at.Z;
                double size = range.Clock < t.Born ? 0.0001 : Far * Math.Tan(t.Size * Math.PI / 180);
                sizes[i].ScaleX = sizes[i].ScaleY = sizes[i].ScaleZ = size;
            }
        }

        // ---- raw mouse ----

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            var device = new[] { new RawDevice { Page = 1, Usage = 2, Flags = 0, Window = handle } };
            RegisterRawInputDevices(device, 1, Marshal.SizeOf(typeof(RawDevice)));
            HwndSource.FromHwnd(handle).AddHook(OnMessage);
        }

        IntPtr OnMessage(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x00FF || !playing || range == null) return IntPtr.Zero;
            RawMouse m;
            int size = Marshal.SizeOf(typeof(RawMouse));
            if (GetRawInputData(l, 0x10000003, out m, ref size, 24) <= 0 || m.Type != 0) return IntPtr.Zero;
            if ((m.Flags & 1) == 0)
            {
                double gain = degreesPerCount * round.Gain * (zoomed ? 0.6 : 1);
                range.Turn(m.X * gain, -m.Y * gain);
            }
            if ((m.Buttons & 1) != 0 && clock.Elapsed.TotalSeconds >= readyUntil) { flash = clock.Elapsed.TotalSeconds; range.Shoot(); }
            if ((m.Buttons & 2) != 0) range.Release();
            if ((m.Buttons & 4) != 0) zoomed = true;
            if ((m.Buttons & 8) != 0) zoomed = false;
            return IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)] struct RawDevice { public ushort Page, Usage; public int Flags; public IntPtr Window; }
        [StructLayout(LayoutKind.Explicit, Size = 48)]
        struct RawMouse
        {
            [FieldOffset(0)] public int Type;
            [FieldOffset(24)] public ushort Flags;
            [FieldOffset(28)] public ushort Buttons;
            [FieldOffset(36)] public int X;
            [FieldOffset(40)] public int Y;
        }
        [StructLayout(LayoutKind.Sequential)] struct ClipBox { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RawDevice[] devices, int count, int size);
        [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr input, int command, out RawMouse data, ref int size, int header);
        [DllImport("user32.dll")] static extern bool ClipCursor(ref ClipBox box);
        [DllImport("user32.dll")] static extern bool ClipCursor(IntPtr none);

        /// <summary>For the live test.</summary>
        internal AimRange Begin(Drill drill) { queue.Enqueue(new Round { Drill = drill, Seconds = 30, Label = "Test" }); Next(); readyUntil = 0; return range; }
        internal int Frames;

        /// <summary>For screenshots: a moment in the middle of a drill.</summary>
        internal FrameworkElement Pretend(Drill drill = Drill.Switching)
        {
            range = new AimRange(drill, 60, 4);
            range.Step(0.4);
            range.Turn(range.WallYaw - 3, 1);
            MakeTargets(range.Targets.Count);
            if (drill == Drill.Edit) { MakeWall(); range.Picked.Add(System.Linq.Enumerable.First(range.Wanted)); }
            Draw();
            menu.Visibility = Visibility.Collapsed;
            cross.Visibility = Visibility.Visible;
            score.Text = "Score 412"; time.Text = "37"; detail.Text = "84%";
            return (FrameworkElement)Content;
        }
    }
}
