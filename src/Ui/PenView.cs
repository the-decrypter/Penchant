using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>A small live picture of the tablet: where the pen is, how hard it presses, and what the tablet is sending.</summary>
    class PenView : InkView
    {
        const double Fade = 0.7, Away = 0.15;
        const int Steps = 6;
        const int Tablet = 0, Trail = 1, Words = 2;

        readonly Host host;
        readonly List<Sample> trail = new List<Sample>(), fresh = new List<Sample>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
        readonly Action<Sample> onSample;
        double now, rate, countedFrom, wordsAt;
        int counted;
        bool running, drawnIdle;

        public PenView(Host host) : base(3)
        {
            this.host = host;
            Height = 92;
            Margin = new Thickness(0, 10, 0, 0);
            onSample = s => { lock (fresh) if (fresh.Count < 2000) fresh.Add(s); };
            timer.Tick += delegate { Tick(); };
            Loaded += delegate { Start(); };
            Unloaded += delegate { Stop(); };
            SizeChanged += delegate { DrawTablet(); DrawTrail(); DrawWords(); };
        }

        void Start()
        {
            if (running) return;
            running = true;
            countedFrom = host.Now;
            host.Engine.Sampled += onSample;
            timer.Start();
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            host.Engine.Sampled -= onSample;
            timer.Stop();
        }

        /// <summary>For tests: as if the tablet had sent this.</summary>
        internal void Feed(Sample s) { onSample(s); }

        /// <summary>For previews: a stroke that has just been drawn.</summary>
        internal void Pretend()
        {
            now = 1;
            rate = 250;
            for (int i = 0; i <= 60; i++)
            {
                double t = i / 60.0;
                trail.Add(new Sample { Time = 0.45 + t * 0.55, X = host.Tablet.Model.Width * (0.15 + 0.6 * t), Y = host.Tablet.Model.Height * (0.5 - 0.28 * Math.Sin(t * 6)), Pressure = 38, RawPressure = 3100 });
            }
        }

        void Tick()
        {
            now = host.Now;
            lock (fresh) { trail.AddRange(fresh); counted += fresh.Count; fresh.Clear(); }
            if (now - countedFrom >= 0.5) { rate = counted / (now - countedFrom); counted = 0; countedFrom = now; }
            trail.RemoveAll(s => now - s.Time > Fade);
            bool idle = trail.Count == 0;
            if (idle && drawnIdle) return;
            drawnIdle = idle;
            DrawTrail();
            if (idle || now - wordsAt > 0.1) { wordsAt = now; DrawWords(); }     // numbers any faster are only a blur
        }

        double Zoom { get { var m = host.Tablet.Model; return Math.Min((ActualHeight - 2) / m.Height, ActualWidth * 0.5 / m.Width); } }
        bool Ready { get { var m = host.Tablet.Model; return m != null && m.Width > 0 && m.Height > 0 && ActualWidth > 0; } }
        bool Here { get { return trail.Count > 0 && now - trail[trail.Count - 1].Time < Away; } }

        Rect Area { get { double w = host.Tablet.Model.Width * Zoom, h = host.Tablet.Model.Height * Zoom; return new Rect(1, (ActualHeight - h) / 2, w, h); } }

        void DrawTablet()
        {
            if (!Ready) return;
            using (var d = Open(Tablet)) d.DrawRoundedRectangle(Kit.Brush("Control"), new Pen(Kit.Brush("Stroke"), 1), Area, 6, 6);
        }

        void DrawTrail()
        {
            if (!Ready) return;
            using (var d = Open(Trail))
            {
                if (trail.Count == 0) return;
                double scale = Zoom;
                var area = Area;
                var accent = Kit.Brush("Accent");
                d.PushClip(new RectangleGeometry(area, 6, 6));
                // A handful of lines, each a little fainter, rather than one for every report.
                var points = new List<Point>();
                int step = -1;
                bool touching = false;
                double pressure = 0;
                for (int i = 0; i <= trail.Count; i++)
                {
                    bool end = i == trail.Count;
                    int mine = end ? -2 : Math.Min(Steps - 1, (int)((1 - (now - trail[i].Time) / Fade) * Steps));
                    bool touches = !end && trail[i].RawPressure > 0, broken = !end && i > 0 && trail[i].Time - trail[i - 1].Time > 0.1;
                    if (mine != step || touches != touching || broken)
                    {
                        if (points.Count > 1) Curve(d, Line(accent, 1.2 + pressure / points.Count / 100 * 4, (step + 1.0) / Steps * (touching ? 1 : 0.35)), points);
                        var from = points.Count > 0 && !broken ? points[points.Count - 1] : (Point?)null;
                        points.Clear();
                        if (from.HasValue) points.Add(from.Value);
                        pressure = 0;
                        step = mine;
                        touching = touches;
                    }
                    if (!end) { points.Add(new Point(area.X + trail[i].X * scale, area.Y + trail[i].Y * scale)); pressure += trail[i].Pressure; }
                }
                if (Here)
                {
                    var last = trail[trail.Count - 1];
                    var at = new Point(area.X + last.X * scale, area.Y + last.Y * scale);
                    var glow = accent.Clone();
                    glow.Opacity = 0.25;
                    glow.Freeze();
                    d.DrawEllipse(glow, null, at, 5 + last.Pressure / 8, 5 + last.Pressure / 8);
                    d.DrawEllipse(accent, null, at, 3, 3);
                }
                d.Pop();
            }
        }

        void DrawWords()
        {
            if (!Ready) return;
            using (var d = Open(Words))
            {
                bool here = Here;
                var last = here ? trail[trail.Count - 1] : new Sample();
                double left = Area.Right + 19, right = ActualWidth;
                Write(d, !here ? "Pen away" : last.RawPressure > 0 ? "Touching" : "Hovering", left, 4, 14, "Fg", right);
                Write(d, here ? last.X.ToString("0.0") + ", " + last.Y.ToString("0.0") + " mm" : "Bring it close to the tablet", left, 26, 12, "FgDim", right);
                Write(d, here && rate > 0 ? rate.ToString("0") + " updates a second" : "", left, 43, 12, "FgDim", right);
                Write(d, "Pressure", left, 64, 12, "FgDim", right);
                Write(d, here ? last.Pressure.ToString("0") + "%" : "", left, 64, 12, "FgDim", right, TextAlignment.Right);
                double bar = Math.Max(0, right - left);
                d.DrawRoundedRectangle(Kit.Brush("Control"), null, new Rect(left, 83, bar, 4), 2, 2);
                if (here && last.Pressure > 0) d.DrawRoundedRectangle(Kit.Brush("Accent"), null, new Rect(left, 83, bar * Math.Min(1, last.Pressure / 100), 4), 2, 2);
            }
        }
    }
}
