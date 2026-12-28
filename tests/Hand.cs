using System;
using System.Collections.Generic;
using System.Linq;
using Penchant.Core;

namespace Penchant.Tests
{
    /// <summary>Printed letters as pen strokes, with a wobble, to test handwriting without a hand.</summary>
    static class Hand
    {
        static readonly Dictionary<char, string> Letters = new Dictionary<char, string> {
            { 'a', "1,.9 .5,1 0,.5 .4,0 1,.4 1,1 1,.3 1.15,0" }, { 'b', "0,2 0,0 0,.6 .5,1 1,.5 .5,0 0,.2" }, { 'c', "1,.85 .5,1 0,.5 .5,0 1,.15" },
            { 'd', "1,.85 .5,1 0,.5 .4,0 1,.4 1,2 1,0" }, { 'e', "0,.5 1,.55 .6,1 .1,.7 .1,.2 .5,0 1,.15" }, { 'f', "1,1.9 .6,2 .4,1.6 .4,0|0,1 .8,1" },
            { 'g', "1,.9 .5,1 0,.5 .4,0 1,.4 1,1 1,-.7 .5,-1 0,-.7" }, { 'h', "0,2 0,0 0,.6 .5,1 .9,.7 .9,0" }, { 'i', ".1,1 .1,0|.1,1.5 .13,1.42" },
            { 'k', "0,2 0,0|.8,1 0,.4 .8,0" }, { 'l', "0,2 0,0" }, { 'm', "0,1 0,0 0,.6 .35,1 .6,.7 .6,0 .6,.6 .95,1 1.2,.7 1.2,0" },
            { 'n', "0,1 0,0 0,.6 .5,1 .9,.7 .9,0" }, { 'o', ".5,1 0,.5 .5,0 1,.5 .5,1" }, { 'p', "0,1 0,-1 0,.6 .5,1 1,.5 .5,0 0,.2" },
            { 'r', "0,1 0,0 0,.6 .3,.95 .7,1" }, { 's', ".9,.85 .5,1 .1,.75 .5,.5 .9,.25 .5,0 0,.15" }, { 't', ".4,1.7 .4,.2 .6,0 .9,.1|0,1 .8,1" },
            { 'u', "0,1 0,.3 .4,0 .9,.4 .9,1 .9,0" }, { 'v', "0,1 .45,0 .9,1" }, { 'w', "0,1 .3,0 .6,.9 .9,0 1.2,1" }, { 'y', "0,1 .45,0|.9,1 .2,-1" } };

        /// <summary>Joined-up writing: every "join" letters in one stroke, leaning, with dots and crosses added after each. mess: mm of unsteadiness.</summary>
        public static List<List<InkPoint>> Join(string word, int join, double lean, double mess, int seed, double size = 5)
        {
            var r = new Random(seed);
            var ink = new List<List<InkPoint>>();
            double x = 12, y = 40;
            for (int from = 0; from < word.Length; from += join)
            {
                var knots = new List<double[]>();
                var extras = new List<List<double[]>>();
                foreach (char c in word.Substring(from, Math.Min(join, word.Length - from)))
                {
                    var parts = Letters[c].Split('|').Select(part => part.Split(' ').Select(k => k.Split(',').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList()).ToList();
                    double grow = 0.88 + r.NextDouble() * 0.24;
                    Func<double[], double[]> put = k => new[] { x + (k[0] * grow + k[1] * lean) * size + (r.NextDouble() - 0.5) * mess, y - k[1] * grow * size + (r.NextDouble() - 0.5) * mess };
                    knots.AddRange(parts[0].Select(put));
                    extras.AddRange(parts.Skip(1).Select(e => e.Select(put).ToList()));
                    x += (parts.SelectMany(q => q).Max(k => k[0]) + 0.4) * size;
                }
                ink.Add(Curve(knots));
                ink.AddRange(extras.Select(Curve));
            }
            return ink;
        }

        /// <summary>A smooth line through the points, the way a hand rounds corners.</summary>
        static List<InkPoint> Curve(List<double[]> k)
        {
            var points = new List<InkPoint>();
            for (int i = 0; i + 1 < k.Count; i++)
            {
                double[] a = k[Math.Max(0, i - 1)], b = k[i], c = k[i + 1], d = k[Math.Min(k.Count - 1, i + 2)];
                int steps = Math.Max(3, (int)(Math.Sqrt((c[0] - b[0]) * (c[0] - b[0]) + (c[1] - b[1]) * (c[1] - b[1])) / 0.35));
                for (int s = i == 0 ? 0 : 1; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    Func<int, double> at = n => 0.5 * (2 * b[n] + (c[n] - a[n]) * t + (2 * a[n] - 5 * b[n] + 4 * c[n] - d[n]) * t * t + (3 * b[n] - a[n] - 3 * c[n] + d[n]) * t * t * t);
                    points.Add(new InkPoint(at(0), at(1), 30));
                }
            }
            return points;
        }

        /// <summary>size: height of a small letter in mm.</summary>
        public static List<List<InkPoint>> Write(string word, double size = 5, double x = 12, double y = 40, int seed = 1)
        {
            var r = new Random(seed);
            var ink = new List<List<InkPoint>>();
            foreach (char c in word)
            {
                if (c == ' ') { x += size * 1.4; continue; }
                double widest = 0, lean = (r.NextDouble() - 0.3) * 0.25, grow = 0.9 + r.NextDouble() * 0.2, lift = (r.NextDouble() - 0.5) * size * 0.15;
                foreach (string part in Letters[c].Split('|'))
                {
                    var knots = part.Split(' ').Select(k => k.Split(',').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
                    var stroke = new List<InkPoint>();
                    for (int i = 1; i < knots.Count; i++)
                    {
                        double dx = knots[i][0] - knots[i - 1][0], dy = knots[i][1] - knots[i - 1][1];
                        int steps = Math.Max(3, (int)(Math.Sqrt(dx * dx + dy * dy) * size / 0.35));
                        for (int s = i == 1 ? 0 : 1; s <= steps; s++)
                        {
                            double u = knots[i - 1][0] + dx * s / steps, v = knots[i - 1][1] + dy * s / steps;
                            widest = Math.Max(widest, u);
                            stroke.Add(new InkPoint(x + (u + v * lean) * size * grow + (r.NextDouble() - 0.5) * 0.08, y - v * size * grow + lift + (r.NextDouble() - 0.5) * 0.08, 30));
                        }
                    }
                    var round = new List<InkPoint>();
                    for (int i = 0; i < stroke.Count; i++)
                    {
                        var near = stroke.Skip(Math.Max(0, i - 2)).Take(Math.Min(i, 2) + 3).ToList();
                        round.Add(new InkPoint(near.Average(p => p.X), near.Average(p => p.Y), 30));
                    }
                    ink.Add(round);
                }
                x += (widest + 0.45) * size;
            }
            return ink;
        }
    }
}
