using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Penchant.Core;

namespace Penchant.Windows
{
    /// <summary>The handwriting recogniser that is part of Windows. It works on this PC, without the internet. Use it from one STA thread.</summary>
    class Handwriting
    {
        static readonly Guid InkDisp = new Guid("937C1A34-151D-4610-9CA6-A8CC9BDB5D83");
        public readonly Dictionary Words = new Dictionary();
        object context;
        bool tried;

        public class Reading
        {
            public string Text = "";
            public int Doubt = 2;       // 0: sure, 1: fairly sure, 2: guessing
            internal List<string> Others = new List<string>();      // less likely readings
        }

        public bool Available
        {
            get
            {
                if (tried) return context != null;
                tried = true;
                try
                {
                    var all = Activator.CreateInstance(Type.GetTypeFromProgID("msinkaut.InkRecognizers", true));
                    int language = System.Globalization.CultureInfo.CurrentUICulture.LCID;
                    object one;
                    try { one = Call(all, "GetDefaultRecognizer", language); }
                    catch (TargetInvocationException) { one = Call(all, "GetDefaultRecognizer", 0); }
                    context = Call(one, "CreateRecognizerContext");
                }
                catch (COMException) { }                // this edition of Windows doesn't have it
                catch (TargetInvocationException) { }   // or not for any of the user's languages
                return context != null;
            }
        }

        /// <summary>Reads the ink. If the first answer isn't a word, looks at what else it might be, and at the ink stood upright.</summary>
        public Reading Read(List<List<InkPoint>> strokes)
        {
            var first = Try(strokes);
            if (!Available || first.Doubt == 0 && first.Text != "" || Makes(first.Text)) return first;
            foreach (double lean in new[] { 0, Lean(strokes) })
            {
                if (lean != 0 && Math.Abs(lean) < 0.12) continue;
                var r = lean == 0 ? first : Try(strokes.Select(s => s.Select(p => new InkPoint(p.X + p.Y * lean, p.Y, p.Pressure)).ToList()).ToList());
                if (lean != 0 && Makes(r.Text)) return r;
                string better = r.Others.FirstOrDefault(Makes);
                if (better != null) return new Reading { Text = better, Doubt = Math.Max(1, r.Doubt) };
            }
            return first;
        }

        static string[] Split(string text) { return text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', '!', '?', '\'', '"')).ToArray(); }
        static bool Plain(string w) { return w.Length > 0 && w.All(c => char.IsLetter(c) || c == '\'' || c == '-') && w.Any(char.IsLetter); }

        /// <summary>Whether all of it is in the dictionary.</summary>
        bool Makes(string text)
        {
            var words = Split(text);
            return words.Length > 0 && words.All(w => Plain(w) && Words.Has(w));
        }

        /// <summary>How far the writing leans to the right, from its up and down strokes.</summary>
        static double Lean(List<List<InkPoint>> ink)
        {
            double sum = 0, weight = 0;
            foreach (var s in ink)
                for (int i = 4; i < s.Count; i += 2)
                {
                    double dx = s[i].X - s[i - 4].X, dy = s[i].Y - s[i - 4].Y;
                    if (dy < 0.3 || Math.Abs(dx) > dy) continue;      // downstrokes show it best
                    sum -= dx; weight += dy;
                }
            return weight < 2 ? 0 : sum / weight;
        }

        Reading Try(List<List<InkPoint>> strokes)
        {
            var reading = new Reading();
            if (!Available) return reading;
            object ink = null;
            try
            {
                ink = Activator.CreateInstance(Type.GetTypeFromCLSID(InkDisp, true));
                foreach (var s in strokes)
                {
                    var points = Even(s);
                    var packet = new int[points.Count * 2];
                    for (int i = 0; i < points.Count; i++) { packet[i * 2] = (int)(points[i].X * 100); packet[i * 2 + 1] = (int)(points[i].Y * 100); }     // hundredths of a mm
                    Call(ink, "CreateStroke", packet, null);
                }
                context.GetType().InvokeMember("Strokes", BindingFlags.PutRefDispProperty, null, context, new[] { Get(ink, "Strokes") });
                Call(context, "EndInkInput");
                var args = new object[] { 0 };
                var byRef = new ParameterModifier(1);
                byRef[0] = true;
                var result = context.GetType().InvokeMember("Recognize", BindingFlags.InvokeMethod, null, context, args, new[] { byRef }, null, null);
                if (result != null)
                {
                    reading.Text = ((string)Get(result, "TopString") ?? "").Trim();
                    reading.Doubt = Convert.ToInt32(Get(result, "TopConfidence"));
                    if (reading.Doubt > 0)
                    {
                        var others = Call(result, "AlternatesFromSelection", 0, -1, 10);
                        int count = Convert.ToInt32(Get(others, "Count"));
                        for (int i = 0; i < count; i++) reading.Others.Add(((string)Get(Call(others, "Item", i), "String") ?? "").Trim());
                    }
                }
            }
            catch (COMException) { }
            catch (TargetInvocationException) { }       // ink it can't make anything of
            finally
            {
                try { context.GetType().InvokeMember("Strokes", BindingFlags.PutRefDispProperty, null, context, new object[] { null }); }
                catch (COMException) { }
                catch (TargetInvocationException) { }
                if (ink != null) Marshal.FinalReleaseComObject(ink);
            }
            return reading;
        }

        /// <summary>Evenly spaced points. A dot needs at least two.</summary>
        static List<InkPoint> Even(List<InkPoint> s)
        {
            var points = new List<InkPoint> { s[0] };
            foreach (var p in s)
            {
                var last = points[points.Count - 1];
                if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) >= 0.15) points.Add(p);
            }
            if (points.Count == 1) points.Add(new InkPoint(s[0].X + 0.1, s[0].Y + 0.1, 0));
            return points;
        }

        static object Call(object on, string name, params object[] args) { return on.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, on, args); }
        static object Get(object on, string name) { return on.GetType().InvokeMember(name, BindingFlags.GetProperty, null, on, null); }

        // ---- is it a word? ----

        static readonly HashSet<string> Short = new HashSet<string>("a i am an as at be by do go he hi if in is it me my no of oh ok on or so to up us we".Split(' '));

        /// <summary>Whether this is good enough to start writing without being asked. Better to miss a word than to grab the pen.</summary>
        public static bool Convincing(Reading r, Dictionary known)
        {
            var words = Split(r.Text);
            if (words.Length == 0 || !words.All(Plain)) return false;
            int letters = words.Sum(w => w.Length);
            if (letters < 2 || !words.Any(w => w.ToLowerInvariant().IndexOfAny("aeiouy".ToCharArray()) >= 0 || w.Any(c => c > 127))) return false;
            bool all = words.All(w => w.Length < 3 ? Short.Contains(w.ToLowerInvariant()) : known.Has(w));
            if (all && r.Doubt <= 1 || r.Doubt == 0 && letters >= 3) return true;
            return letters >= 4 && words.All(known.Common);     // a guess, but at an everyday word
        }
    }
}
