using System;
using System.Collections.Generic;
using System.Linq;

namespace Penchant.Core
{
    /// <summary>Measures how healthy a tablet's signal is from the positions it sends.</summary>
    public class SignalStats
    {
        public const int Columns = 12, Rows = 9;
        const double StillWindow = 0.5;     // seconds

        readonly double width, height;
        readonly bool[,] covered = new bool[Columns, Rows];
        readonly List<double> intervals = new List<double>();
        readonly Queue<Sample> recent = new Queue<Sample>();
        readonly HashSet<int> levels = new HashSet<int>();
        double lastTime = -1;

        public int Dropouts { get; private set; }
        public double MaxPressure { get; private set; }
        public int MaxRawPressure { get; private set; }
        public bool Tilt { get; private set; }
        public double Travel { get; private set; }
        /// <summary>Shake while holding still, in mm. NaN until the pen has been held still.</summary>
        public double Shake { get; private set; }
        public int PressureLevels { get { return levels.Count; } }
        public int CoveredCells { get; private set; }

        public SignalStats(double width, double height) { this.width = width; this.height = height; Shake = double.NaN; }

        public bool IsCovered(int column, int row) { return covered[column, row]; }

        /// <summary>Reports per second, from the typical gap between them.</summary>
        public double Rate
        {
            get
            {
                if (intervals.Count < 50) return 0;
                return intervals.Count / intervals.Sum();
            }
        }

        public void Add(Sample s)
        {
            double gap = s.Time - lastTime;
            if (lastTime >= 0 && gap < 0.1)
            {
                if (gap > 0.03) Dropouts++;
                else if (intervals.Count < 4000) intervals.Add(gap);
                var before = recent.Count > 0 ? recent.Last() : s;
                Travel += Distance(before, s);
            }
            else recent.Clear();
            lastTime = s.Time;

            int column = Math.Max(0, Math.Min(Columns - 1, (int)(s.X / width * Columns))), row = Math.Max(0, Math.Min(Rows - 1, (int)(s.Y / height * Rows)));
            if (!covered[column, row]) { covered[column, row] = true; CoveredCells++; }

            if (s.Pressure > MaxPressure) MaxPressure = s.Pressure;
            if (s.RawPressure > MaxRawPressure) MaxRawPressure = s.RawPressure;
            if (s.RawPressure > 0) levels.Add(s.RawPressure);
            if (s.TiltX != 0 || s.TiltY != 0) Tilt = true;

            recent.Enqueue(s);
            while (s.Time - recent.Peek().Time > StillWindow) recent.Dequeue();
            if (recent.Count > 25 && s.Time - recent.Peek().Time > StillWindow * 0.8)
            {
                double shake = Spread(recent);
                if (shake < 1.5 && (double.IsNaN(Shake) || shake < Shake)) Shake = shake;
            }
        }

        /// <summary>Typical distance from the average position, in mm.</summary>
        public static double Spread(IEnumerable<Sample> samples)
        {
            var list = samples.ToList();
            double x = list.Average(s => s.X), y = list.Average(s => s.Y);
            return Math.Sqrt(list.Average(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y)));
        }

        public static double Distance(Sample a, Sample b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
    }

    /// <summary>Turns what the tutorial measured into settings.</summary>
    public static class Advice
    {
        /// <summary>One relaxed sweep should cross most of the screen.</summary>
        public static double Speed(IList<double> sweeps, double screenWidth)
        {
            return Math.Round(Clamp(screenWidth * 0.9 / sweeps.Average(), 4, 200));
        }

        /// <summary>Shakier hands get more smoothing, up to the point where lag would be noticeable.</summary>
        public static double Smoothing(double shake) { return Math.Round(Clamp(15 + shake * 150, 10, 65)); }

        /// <summary>Under half of the lightest tap, so taps always register but resting the pen doesn't.</summary>
        public static double TipPressure(IList<double> peaks) { return Math.Round(Clamp(peaks.Min() * 0.4, 1, 25)); }

        public static double Steadiness(IList<double> drifts) { return Math.Round(Clamp(drifts.Max() * 1.4, 0.4, 2.5), 1); }

        /// <summary>A little longer than the slowest double-tap, so a second touch is never missed.</summary>
        public static double TapDrag(IList<double> gaps) { return Math.Round(Clamp(gaps.Max() * 1.5, 0.22, 0.45), 2); }

        public static double DoublePress(IList<double> gaps) { return Math.Round(Clamp(gaps.Max() * 1.4, 0.25, 0.6), 2); }

        static double Clamp(double v, double min, double max) { return Math.Max(min, Math.Min(max, v)); }
    }
}
