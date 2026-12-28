using System;
using System.Collections.Generic;
using System.Linq;

namespace Penchant.Core
{
    public struct InkPoint
    {
        public double X, Y, Pressure;       // mm, percent
        public InkPoint(double x, double y, double pressure) { X = x; Y = y; Pressure = pressure; }
    }

    public enum InkStep
    {
        Maybe,          // looks like writing; nothing has been taken over yet
        Changed,        // another stroke of a word being written
        Done,           // the pen has rested: this is the word
        Stopped,        // called off
        On, Off,        // write mode, from a button
        Erase           // take back the last word
    }

    /// <summary>Collects pen strokes and tells writing from pointing. What the word is, and whether there is anywhere to type it, is decided elsewhere.</summary>
    public class Writer
    {
        const double Gap = 0.8;     // seconds between two strokes of one word

        readonly List<List<InkPoint>> strokes = new List<List<InkPoint>>();
        List<InkPoint> stroke;
        double lastContact;

        /// <summary>The pen writes instead of moving the cursor.</summary>
        public bool Taking { get; private set; }
        /// <summary>Write mode is on, rather than a word having been noticed.</summary>
        public bool Manual { get; private set; }
        public int Word { get; private set; }
        public bool Down { get { return stroke != null; } }
        public bool Empty { get { return strokes.Count == 0; } }
        public double LastContact { get { return lastContact; } }

        public void Add(double x, double y, double pressure, double now)
        {
            if (stroke == null)
            {
                if (!Taking && !Empty && now - lastContact > Gap) Clear();
                stroke = new List<InkPoint>();
                strokes.Add(stroke);
            }
            stroke.Add(new InkPoint(x, y, pressure));
            lastContact = now;
        }

        /// <summary>True if a stroke has just ended.</summary>
        public bool Up()
        {
            if (stroke == null) return false;
            stroke = null;
            return true;
        }

        public void Clear() { strokes.Clear(); stroke = null; Word++; }
        public void Take() { Taking = true; }
        /// <summary>Something happened, so write mode shouldn't time out yet.</summary>
        public void Touch(double now) { lastContact = now; }
        public void StartManual(double now) { Clear(); Taking = Manual = true; lastContact = now; }
        public void Release() { Clear(); Taking = Manual = false; }
        public bool Stale(double now) { return !Taking && !Empty && stroke == null && now - lastContact > Gap; }

        public List<List<InkPoint>> Copy() { return strokes.Select(s => s.ToList()).ToList(); }

        /// <summary>Letters are small, go up and down, and march to the right. Pointing is a few plain slides.</summary>
        public static bool LooksWritten(List<List<InkPoint>> ink)
        {
            if (ink.Count == 0) return false;
            var all = ink.SelectMany(s => s).ToList();
            if (all.Count < 25) return false;
            double left = all.Min(p => p.X), right = all.Max(p => p.X), top = all.Min(p => p.Y), bottom = all.Max(p => p.Y), w = right - left, h = bottom - top;
            if (h < 2 || h > 45 || w < 2.5) return false;
            double path = 0;
            int turns = 0;
            foreach (var s in ink)
            {
                for (int i = 1; i < s.Count; i++) path += Math.Sqrt((s[i].X - s[i - 1].X) * (s[i].X - s[i - 1].X) + (s[i].Y - s[i - 1].Y) * (s[i].Y - s[i - 1].Y));
                turns += Turns(s, Math.Max(0.5, h * 0.12));
            }
            if (turns < 1 || turns + ink.Count < 4 || path < 1.7 * Math.Sqrt(w * w + h * h)) return false;
            // Dots and crosses may come last, after a whole joined-up word.
            return ink.Max(k => k[k.Count - 1].X) - ink[0][0].X > w * 0.35 && (ink.Count > 1 || turns >= 3);
        }

        /// <summary>How often a stroke changes between going up and going down.</summary>
        static int Turns(List<InkPoint> s, double least)
        {
            int turns = 0, way = 0;
            double far = s[0].Y;
            foreach (var p in s)
            {
                if (way >= 0 && p.Y > far || way <= 0 && p.Y < far && way != 0) { far = p.Y; if (way != 0) continue; }
                if (way == 0) { if (Math.Abs(p.Y - s[0].Y) >= least) { way = Math.Sign(p.Y - s[0].Y); far = p.Y; } continue; }
                if ((far - p.Y) * way >= least) { way = -way; far = p.Y; turns++; }
            }
            return turns;
        }
    }
}
