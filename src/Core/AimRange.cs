using System;
using System.Collections.Generic;
using System.Linq;

namespace Penchant.Core
{
    /// <summary>A game's turning speed: degrees per mouse count at sensitivity 1.</summary>
    public class GameInfo
    {
        public string Name;
        public double Yaw, Usual;
        public GameInfo(string name, double yaw, double usual) { Name = name; Yaw = yaw; Usual = usual; }

        public static readonly GameInfo[] All = {
            new GameInfo("Fortnite", 0.005555, 8), new GameInfo("Valorant", 0.07, 0.4), new GameInfo("Counter-Strike 2", 0.022, 1.2),
            new GameInfo("Apex Legends", 0.022, 1.5), new GameInfo("Overwatch 2", 0.0066, 5), new GameInfo("Another game", 0.022, 1) };

        public static GameInfo Find(string name) { return All.FirstOrDefault(g => g.Name == name) ?? All[All.Length - 1]; }

        /// <summary>Mouse counts per millimetre of pen that turn a full circle in this many centimetres.</summary>
        public static double CountsPerMm(double degreesPerCount, double cmPer360) { return 360 / Math.Max(1e-6, degreesPerCount) / (cmPer360 * 10); }
    }

    public enum Drill { Flick, Tracking, Switching, Peek, Edit }

    public class Target
    {
        public double Yaw, Pitch, Size;     // degrees from straight ahead; Size is the radius
        public double Speed, Born, Until;
        public double HitsLeft;
    }

    /// <summary>The rules of the aim trainer, without any drawing.</summary>
    public class AimRange
    {
        readonly Random random;
        readonly List<double> times = new List<double>();
        double nextTurn, onTarget, watched;

        public readonly Drill Drill;
        public readonly List<Target> Targets = new List<Target>();
        public double Yaw, Pitch;
        public double Clock { get; private set; }
        public double Length { get; private set; }
        public int Shots { get; private set; }
        public int Hits { get; private set; }
        public int Missed { get; private set; }

        public AimRange(Drill drill, double length, int seed)
        {
            Drill = drill;
            Length = length;
            random = new Random(seed);
            int count = drill == Drill.Switching ? 3 : drill == Drill.Edit ? 0 : 1;
            if (drill == Drill.Edit) NewWall();
            for (int i = 0; i < count; i++) Targets.Add(Place(new Target()));
        }

        public bool Over { get { return Clock >= Length; } }
        public double Accuracy { get { return Drill == Drill.Tracking ? (watched > 0 ? onTarget / watched : 0) : Shots == 0 ? 0 : (double)Hits / Shots; } }
        public double AverageTime { get { return times.Count == 0 ? 0 : times.Average(); } }

        /// <summary>Comparable between runs of the same drill. Speed counts, and so does not missing.</summary>
        public double Score
        {
            get
            {
                if (Drill == Drill.Tracking) return Math.Round(1000 * Accuracy);
                double minutes = Math.Max(1, Math.Min(Clock, Length)) / 60;
                return Math.Round(Hits / minutes * (Drill == Drill.Edit ? 20 : 10) * (0.4 + 0.6 * Accuracy));
            }
        }

        public void Turn(double yaw, double pitch)
        {
            Yaw = Wrap(Yaw + yaw);
            Pitch = Math.Max(-85, Math.Min(85, Pitch + pitch));
            if (picking) Pick();
        }

        void Pick() { int t = Tile(); if (t >= 0) Picked.Add(t); }

        public void Step(double dt)
        {
            if (Over) return;
            Clock += dt;
            if (Drill == Drill.Tracking || Drill == Drill.Switching)
            {
                if (Clock > nextTurn)
                {
                    foreach (var t in Targets) t.Speed = (random.Next(2) == 0 ? -1 : 1) * (12 + random.NextDouble() * 22);
                    nextTurn = Clock + 0.5 + random.NextDouble() * 1.1;
                }
                foreach (var t in Targets)
                {
                    t.Yaw += t.Speed * dt;
                    if (Math.Abs(t.Yaw) > 38) { t.Yaw = Math.Sign(t.Yaw) * 38; t.Speed = -t.Speed; }
                }
            }
            if (Drill == Drill.Tracking)
            {
                watched += dt;
                if (Aimed() != null) { onTarget += dt; Hits++; }
            }
            if (Drill == Drill.Peek && Clock > Targets[0].Until) { Missed++; Shots++; Place(Targets[0]); }
        }

        // ---- editing: a wall of nine tiles. Drag across the marked ones and let go. ----

        public const double WallDistance = 14, TileSize = 4;
        public double WallYaw { get; private set; }
        public readonly HashSet<int> Wanted = new HashSet<int>(), Picked = new HashSet<int>();
        bool picking;
        double wallBorn;

        void NewWall()
        {
            double old = WallYaw;
            do WallYaw = random.NextDouble() * 80 - 40; while (Math.Abs(WallYaw - old) < 15);
            Wanted.Clear();
            Picked.Clear();
            int at = random.Next(9), length = 2 + random.Next(3);
            Wanted.Add(at);
            while (Wanted.Count < length)
            {
                int x = at % 3, y = at / 3, way = random.Next(4);
                x += way == 0 ? 1 : way == 1 ? -1 : 0;
                y += way == 2 ? 1 : way == 3 ? -1 : 0;
                if (x < 0 || x > 2 || y < 0 || y > 2) continue;
                at = y * 3 + x;
                Wanted.Add(at);
            }
            wallBorn = Clock;
        }

        /// <summary>The tile being looked at, counted from the top left, or -1.</summary>
        public int Tile()
        {
            double r = Math.PI / 180, turn = Wrap(Yaw - WallYaw) * r;
            if (Math.Abs(turn) > 1.4) return -1;
            double u = Math.Tan(turn) * WallDistance / TileSize + 1.5, v = 1.5 - Math.Tan(Pitch * r) / Math.Cos(turn) * WallDistance / TileSize;
            return u < 0 || u >= 3 || v < 0 || v >= 3 ? -1 : (int)v * 3 + (int)u;
        }

        /// <summary>Letting go of the button. True if exactly the marked tiles were picked.</summary>
        public bool Release()
        {
            if (!picking) return false;
            picking = false;
            if (Picked.Count == 0) return false;
            Shots++;
            bool right = Picked.SetEquals(Wanted);
            Picked.Clear();
            if (right) { Hits++; times.Add(Clock - wallBorn); NewWall(); }
            return right;
        }

        /// <summary>True if something was hit.</summary>
        public bool Shoot()
        {
            if (Over || Drill == Drill.Tracking) return false;
            if (Drill == Drill.Edit) { picking = true; Pick(); return false; }
            Shots++;
            var t = Aimed();
            if (t == null || Clock < t.Born) return false;
            Hits++;
            times.Add(Clock - t.Born);
            Place(t);
            return true;
        }

        public Target Aimed() { return Targets.FirstOrDefault(t => Clock >= t.Born && Angle(Yaw, Pitch, t.Yaw, t.Pitch) <= t.Size); }

        Target Place(Target t)
        {
            double yaw, pitch;
            int tries = 0;
            do
            {
                yaw = random.NextDouble() * 64 - 32;
                pitch = Drill == Drill.Flick ? random.NextDouble() * 26 - 11 : random.NextDouble() * 6 - 3;
            } while (++tries < 30 && (Math.Abs(yaw - t.Yaw) < 8 || Targets.Any(o => o != t && Math.Abs(o.Yaw - yaw) < 9)));
            t.Yaw = yaw; t.Pitch = pitch;
            t.Size = Drill == Drill.Tracking ? 2.4 : Drill == Drill.Switching ? 2.1 : 1.7;
            t.Born = Clock + (Drill == Drill.Peek ? 0.3 + random.NextDouble() * 0.9 : 0);
            t.Until = t.Born + 1.4;
            return t;
        }

        /// <summary>Degrees between two directions.</summary>
        public static double Angle(double yaw1, double pitch1, double yaw2, double pitch2)
        {
            double r = Math.PI / 180, a = pitch1 * r, b = pitch2 * r;
            double c = Math.Sin(a) * Math.Sin(b) + Math.Cos(a) * Math.Cos(b) * Math.Cos((yaw1 - yaw2) * r);
            return Math.Acos(Math.Max(-1, Math.Min(1, c))) / r;
        }

        static double Wrap(double a) { while (a > 180) a -= 360; while (a < -180) a += 360; return a; }
    }
}
