using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>Teaches where the tablet ends: look first, then stop short of each edge without looking.</summary>
    class EdgeTrainer : StepWindow
    {
        const int Rounds = 8;
        const double Over = 1.0;        // mm: closer than this and the pen has run off

        static readonly Edges[] Sides = { Edges.Left, Edges.Right, Edges.Top, Edges.Bottom };
        readonly List<Edges> order = new List<Edges>();
        readonly List<double> misses = new List<double>();
        readonly TabletMap map;
        readonly TextBlock ask = Kit.Text("", 30, "Fg", true), told = Kit.Text("", 15, "FgDim");
        Edges seen;
        Sample from, at;
        bool sliding;

        public EdgeTrainer(Host host) : base(host, "Penchant edge trainer", "Close", "Finish")
        {
            map = new TabletMap(host) { Width = 420, Height = 250 };
            ask.HorizontalAlignment = told.HorizontalAlignment = HorizontalAlignment.Center;
            ask.TextAlignment = told.TextAlignment = TextAlignment.Center;
            Watch = delegate { if (sliding && Host.Now - at.Time > 0.12) Landed(); };       // the pen ran off, or was lifted high
            Steps = new List<Step> {
                new Step { Title = "Feel where it ends", Text = "Slide the pen slowly to all four sides. Each one lights up as you reach it. Look at the tablet as much as you like.",
                    Show = () => { frame = () => map.Draw(at, Host.Now - at.Time < 0.15, seen); return Centre(map); },
                    Sample = Explore, Done = () => seen == (Edges.Left | Edges.Right | Edges.Top | Edges.Bottom) },
                new Step { Title = "Now without looking", Text = "Look at the screen, not your hand. Put the pen near the middle, slide the way it says, and stop as close to the edge as you dare. Then lift.",
                    Show = Game, Sample = Slide, Done = () => misses.Count >= Rounds },
                new Step { Title = "How you did", Text = "Do it again some other day and see whether it gets closer.", Show = Results, Done = () => true } };
            Show(0);
        }

        double Distance(Sample s, Edges side)
        {
            return side == Edges.Left ? s.X : side == Edges.Right ? Model.Width - s.X : side == Edges.Top ? s.Y : Model.Height - s.Y;
        }

        void Explore(Sample s)
        {
            if (s.RawPressure == 0) return;
            at = s;
            foreach (var side in Sides) if (Distance(s, side) < 3) seen |= side;
        }

        UIElement Game()
        {
            var random = new Random();
            order.Clear();
            misses.Clear();
            sliding = false;
            while (order.Count < Rounds) order.AddRange(Sides.OrderBy(s => random.Next()));
            told.Text = "";
            Ask();
            var count = (FrameworkElement)Counter(Rounds, () => misses.Count);
            count.Margin = new Thickness(0, 22, 0, 0);
            return Centre(Kit.Stack(ask, told, count));
        }

        static string Way(Edges side) { return side == Edges.Left ? "left" : side == Edges.Right ? "right" : side == Edges.Top ? "up" : "down"; }
        void Ask() { ask.Text = misses.Count >= Rounds ? "That's all of them" : "Slide " + Way(order[misses.Count]); }

        void Slide(Sample s)
        {
            if (misses.Count >= Rounds) return;
            if (s.RawPressure == 0) { if (sliding) Landed(); return; }
            if (!sliding) { sliding = true; from = s; }
            at = s;
        }

        void Landed()
        {
            sliding = false;
            if (misses.Count >= Rounds) return;
            var side = order[misses.Count];
            double moved = Distance(from, side) - Distance(at, side), left = Math.Max(0, Distance(at, side));
            if (moved < 12) { told.Text = "Start nearer the middle and slide " + Way(side) + "."; return; }
            misses.Add(left);
            told.Text = Verdict(left);
            Ask();
        }

        internal static string Verdict(double left)
        {
            return left < Over ? "Too far, that ran off the edge" : left.ToString("0") + " mm from the edge. " + (left <= 5 ? "Very close!" : left <= 12 ? "Good" : "There's more room than you think");
        }

        internal void Pretend()
        {
            seen = Edges.Left | Edges.Top;
            at = new Sample { X = Model.Width * 0.3, Y = 5, RawPressure = 1, Pressure = 20 };
            order.AddRange(new[] { Edges.Left, Edges.Right, Edges.Top, Edges.Bottom, Edges.Right, Edges.Left, Edges.Bottom, Edges.Top });
            misses.AddRange(new[] { 14.0, 0.2, 9, 11, 6, 4, 3, 5 });
        }

        UIElement Results()
        {
            frame = null;
            if (misses.Count == 0) return Centre(Kit.Text("Go back a step and slide a few times first.", 14, "FgDim"));
            var grid = new Grid { Width = 420 };
            foreach (double w in new[] { 200.0, 110, 110 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            Line(grid, "", null, new[] { "Distance", "Ran off" }, -1, true);
            foreach (var side in Sides)
            {
                var mine = misses.Where((m, i) => order[i] == side).ToList();
                if (mine.Count > 0) Line(grid, side == Edges.Left ? "Left" : side == Edges.Right ? "Right" : side == Edges.Top ? "Top" : "Bottom", null, new[] { mine.Average().ToString("0") + " mm", mine.Count(m => m < Over).ToString() }, 0, false);
            }
            var beep = Kit.Switch("Beep near the edge", "Faster the closer you get, in any touchpad or mouse mode", S.EdgeBeep, v => { S.EdgeBeep = v; Host.SaveSoon(); });
            beep.Margin = new Thickness(0, 16, 0, 6);
            return Centre(Kit.Stack(grid, beep, Kit.Buttons(Kit.Button("Try again", () => Show(1)))));
        }
    }

    /// <summary>The tablet seen from above, with the sides that have been reached.</summary>
    class TabletMap : InkView
    {
        readonly Host host;
        public TabletMap(Host host) : base(1) { this.host = host; }

        public void Draw(Sample s, bool here, Edges reached)
        {
            var m = host.Tablet.Model ?? Penchant.Tablets.TabletModel.Unknown;
            double scale = Math.Min((Width - 12) / m.Width, (Height - 12) / m.Height), w = m.Width * scale, h = m.Height * scale, x = (Width - w) / 2, y = (Height - h) / 2;
            using (var d = Open(0))
            {
                d.DrawRoundedRectangle(Kit.Brush("Control"), new Pen(Kit.Brush("Stroke"), 1), new Rect(x, y, w, h), 8, 8);
                var good = Line(Kit.Brush("Good"), 4, 1);
                if ((reached & Edges.Left) != 0) d.DrawLine(good, new Point(x, y + 10), new Point(x, y + h - 10));
                if ((reached & Edges.Right) != 0) d.DrawLine(good, new Point(x + w, y + 10), new Point(x + w, y + h - 10));
                if ((reached & Edges.Top) != 0) d.DrawLine(good, new Point(x + 10, y), new Point(x + w - 10, y));
                if ((reached & Edges.Bottom) != 0) d.DrawLine(good, new Point(x + 10, y + h), new Point(x + w - 10, y + h));
                if (here) d.DrawEllipse(Kit.Brush("Accent"), null, new Point(x + s.X * scale, y + s.Y * scale), 7, 7);
            }
        }
    }
}
