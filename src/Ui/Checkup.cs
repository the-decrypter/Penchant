using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Penchant.Core;
using Penchant.Tablets;

namespace Penchant.Ui
{
    /// <summary>Scribble over the tablet, and it says what works and what doesn't.</summary>
    class Checkup : GuideWindow
    {
        enum Verdict { Waiting, Good, Caution, Bad }

        class Line { public string Name, Detail; public Verdict Verdict; }

        readonly SignalStats stats;
        readonly TabletModel model;
        readonly HashSet<int> pressed = new HashSet<int>();
        readonly Rectangle[,] cells = new Rectangle[SignalStats.Columns, SignalStats.Rows];
        readonly StackPanel results = new StackPanel();
        readonly Ellipse pen = new Ellipse { Width = 12, Height = 12 };
        readonly Canvas canvas = new Canvas();
        readonly TextBlock summary = Kit.Text("", 14, "Fg", true);
        const double PadWidth = 380;
        readonly double padHeight;
        int frames;
        string shown;

        public Checkup(Host host) : base(host, "Tablet check", 760, 560)
        {
            model = host.Tablet.Model ?? TabletModel.Unknown;
            stats = new SignalStats(model.Width, model.Height);
            padHeight = Math.Min(330, PadWidth * model.Height / model.Width);
            canvas.Width = PadWidth;
            canvas.Height = padHeight;
            for (int x = 0; x < SignalStats.Columns; x++)
                for (int y = 0; y < SignalStats.Rows; y++)
                {
                    var cell = new Rectangle { Width = PadWidth / SignalStats.Columns - 2, Height = padHeight / SignalStats.Rows - 2, RadiusX = 2, RadiusY = 2 };
                    cell.SetResourceReference(Shape.FillProperty, "Control");
                    Canvas.SetLeft(cell, x * PadWidth / SignalStats.Columns);
                    Canvas.SetTop(cell, y * padHeight / SignalStats.Rows);
                    canvas.Children.Add(cell);
                    cells[x, y] = cell;
                }
            pen.SetResourceReference(Shape.FillProperty, "Fg");
            canvas.Children.Add(pen);

            var left = Kit.Stack(canvas, summary, Kit.Buttons(Kit.Button("Start over", () => { Close(); host.ShowCheckup(); }), Kit.Button("Copy report", () => Clipboard.SetText(Report()))));
            summary.Margin = new Thickness(0, 14, 0, 4);
            left.Width = PadWidth;
            left.Margin = new Thickness(0, 0, 24, 0);
            var row = new DockPanel();
            row.Children.Add(left);
            row.Children.Add(new ScrollViewer { Content = results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var head = Kit.Stack(Kit.Text("Check my tablet", 24, "Fg", true), Kit.Text("Scribble over the whole tablet until the grid fills. Press hard at least once, press every button, and hold the pen still for a second.", 14, "FgDim"));
            head.Margin = new Thickness(0, 0, 0, 16);
            DockPanel.SetDock(head, Dock.Top);
            var root = new DockPanel { Margin = new Thickness(28, 22, 24, 16) };
            root.Children.Add(head);
            root.Children.Add(row);
            Content = root;
            Update();
        }

        protected override void OnSample(Sample s)
        {
            stats.Add(s);
            double x = s.X / model.Width * PadWidth, y = s.Y / model.Height * padHeight;
            Canvas.SetLeft(pen, x - 6);
            Canvas.SetTop(pen, y - 6);
            int column = Math.Max(0, Math.Min(SignalStats.Columns - 1, (int)(x / PadWidth * SignalStats.Columns))), row = Math.Max(0, Math.Min(SignalStats.Rows - 1, (int)(y / padHeight * SignalStats.Rows)));
            cells[column, row].SetResourceReference(Shape.FillProperty, "Accent");
        }

        protected override void OnInput(int input, bool down) { if (down) pressed.Add(input); }
        protected override void OnFrame() { if (++frames % 15 == 0) Update(); }

        List<Line> Judge()
        {
            var lines = new List<Line>();
            bool connected = Host.Tablet.State == TabletState.Connected;
            Add(lines, "Connection", connected ? Verdict.Good : Verdict.Bad, connected ? model.Name + (Host.Tablet.Firmware == null ? "" : ", firmware " + Host.Tablet.Firmware) : "No tablet connected");
            double rate = stats.Rate;
            Add(lines, "Reports", rate == 0 ? Verdict.Waiting : rate > 110 ? Verdict.Good : Verdict.Caution, rate == 0 ? "Move the pen" : rate.ToString("0") + " a second");
            Add(lines, "Signal", rate == 0 ? Verdict.Waiting : stats.Dropouts < 4 ? Verdict.Good : stats.Dropouts < 15 ? Verdict.Caution : Verdict.Bad,
                rate == 0 ? "Move the pen" : stats.Dropouts < 4 ? "Steady" : stats.Dropouts + " short gaps. Try another USB port or cable");
            int all = SignalStats.Columns * SignalStats.Rows, percent = stats.CoveredCells * 100 / all;
            Add(lines, "Surface", percent > 97 ? Verdict.Good : Verdict.Waiting, percent > 97 ? "Responds everywhere" : percent + "% tried. A square that won't fill is a dead spot");
            Add(lines, "Pressure", stats.MaxPressure == 0 ? Verdict.Waiting : stats.MaxPressure > 85 ? Verdict.Good : Verdict.Waiting,
                stats.MaxPressure == 0 ? "Press down" : "Reached " + stats.MaxPressure.ToString("0") + "%, " + stats.PressureLevels + " different levels" + (stats.MaxPressure > 85 ? "" : ". Press harder"));
            Add(lines, "Steadiness", double.IsNaN(stats.Shake) ? Verdict.Waiting : stats.Shake < 0.35 ? Verdict.Good : Verdict.Caution,
                double.IsNaN(stats.Shake) ? "Hold the pen still" : stats.Shake.ToString("0.00") + " mm of shake" + (stats.Shake < 0.35 ? "" : ". A charger or monitor close by can cause this"));
            int expected = model.PenButtons + model.Buttons, got = pressed.Count(i => i >= Inputs.Pen1 && i <= Inputs.Pen3 || i >= Inputs.Button1 && i < Inputs.WheelUp);
            Add(lines, "Buttons", got >= expected ? Verdict.Good : Verdict.Waiting, got + " of " + expected + " pressed");
            Add(lines, "Tilt", stats.Tilt ? Verdict.Good : Verdict.Waiting, stats.Tilt ? "Reported" : "Not seen. Many tablets don't have it");
            var drivers = Host.OtherDrivers();
            Add(lines, "Other drivers", drivers.Count == 0 ? Verdict.Good : Verdict.Bad, drivers.Count == 0 ? "None running" : string.Join(", ", drivers) + " is running and will get in the way");
            return lines;
        }

        static void Add(List<Line> lines, string name, Verdict v, string detail) { lines.Add(new Line { Name = name, Verdict = v, Detail = detail }); }

        void Update()
        {
            var lines = Judge();
            int problems = lines.Count(l => l.Verdict == Verdict.Bad || l.Verdict == Verdict.Caution), waiting = lines.Count(l => l.Verdict == Verdict.Waiting && l.Name != "Tilt");
            summary.Text = problems > 0 ? (problems == 1 ? "One thing to look at" : problems + " things to look at") : waiting > 0 ? waiting + " still to test" : "Everything works";
            string text = string.Join("|", lines.Select(l => l.Verdict + l.Detail));
            if (text == shown) return;
            shown = text;
            results.Children.Clear();
            string[] glyphs = { "\uE823", "\uE73E", "\uE7BA", "\uE711" }, brushes = { "FgDim", "Good", "Caution", "Bad" };
            foreach (var l in lines)
            {
                var row = Kit.Row(l.Name, l.Detail, null, glyphs[(int)l.Verdict]);
                row.Children.OfType<TextBlock>().First().SetResourceReference(TextBlock.ForegroundProperty, brushes[(int)l.Verdict]);
                results.Children.Add(Kit.Card(row));
            }
        }

        /// <summary>Plain text for a bug report. Nothing about the person or the PC beyond versions.</summary>
        string Report()
        {
            var b = new StringBuilder("Penchant " + Penchant.Update.Updater.Current + ", " + Environment.OSVersion.VersionString + Environment.NewLine);
            foreach (var l in Judge()) b.AppendLine("[" + l.Verdict + "] " + l.Name + ": " + l.Detail);
            return b.ToString();
        }
    }
}
