using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>Learns what a slide, a tap and a hard press look like from this hand on this tablet. Gestures stay off until it's done.</summary>
    class GestureSetup : StepWindow
    {
        const int Taps = 6, HardTaps = 5, Holds = 2;

        readonly List<double> soft = new List<double>(), hard = new List<double>(), slides = new List<double>(), holds = new List<double>();
        readonly TextBlock fingerText = Kit.Text("", 15);
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        double slid, peak, farthest, zoomed, fingerStart = -1, fingerSeen = -10;
        int fingerSamples;
        bool touching;
        Sample start;
        GestureFit fit;

        public GestureSetup(Host host) : base(host, "Pen gestures setup", "Cancel", "Turn gestures on")
        {
            Steps = Build();
            Show(0);
        }

        bool TapsClick { get { return S.Current.TapClick || Model.PenButtons == 0; } }

        List<Step> Build()
        {
            var all = new List<Step> {
                new Step
                {
                    Title = "Pen gestures", Text = "Your pen can do more than tap. " + (TapsClick ? "This takes a minute and measures your own hand, so gestures only fire when you mean them." : "Only the pen buttons click, so these are the ones along the edges.") + "",
                    Show = Overview, Done = () => Host.Tablet.State == Tablets.TabletState.Connected
                },
                new Step
                {
                    Title = "Does it feel a finger?", Text = "Put the pen well away from the tablet, then slide a bare finger around on it. Some tablets react to touch, most only to their own pen.",
                    Show = () => { fingerStart = -1; fingerSamples = 0; frame = FingerCheck; return Centre(fingerText); },
                    Sample = s => { if (fingerStart > 0 && Host.Now - fingerStart > 0.3) { if (s.RawPressure > 0) fingerSamples++; } fingerSeen = Host.Now; },
                    Done = () => fingerStart > 0 && (Host.Now - fingerStart > 6 || fingerSamples > 30)
                },
                new Step
                {
                    Title = "Slide around", Text = "Now the pen. Slide it over the tablet the way you normally do, for about three seconds. This shows how hard you press without thinking about it.",
                    Show = () => Bar(() => slid / 3), Sample = Slide, Done = () => slid >= 3, Taps = true, Needed = true
                },
                new Step { Title = "Tap normally", Text = "Tap six times, like clicking.", Show = () => { soft.Clear(); return Counter(Taps, () => soft.Count); }, Sample = s => Tap(s, soft, Taps), Done = () => soft.Count >= Taps, Taps = true, Needed = true },
                new Step { Title = "Now tap hard", Text = "Five firm taps, clearly harder than before. This becomes your right click.", Show = () => { hard.Clear(); return Counter(HardTaps, () => hard.Count); }, Sample = s => Tap(s, hard, HardTaps), Done = () => hard.Count >= HardTaps, Taps = true, Needed = true },
                new Step { Title = "Touch and hold", Text = "Touch one spot, keep still until the circle fills, and lift. Twice. This also right-clicks, whatever the pressure.", Show = () => { holds.Clear(); touching = false; return Counter(Holds, () => holds.Count); }, Sample = Hold, Done = () => holds.Count >= Holds, Taps = true, Needed = true },
                new Step { Title = "Zoom", Text = "Touch down right at the left edge of the tablet and slide up to zoom in, down to zoom out. Try it on this shape.", Show = Shape, Sample = Zoom, Done = () => zoomed > 25, Taps = true },
                new Step { Title = "What you'll get", Text = "Turn off anything you don't want. All of it is under Experiments, from the taskbar icon.", Show = Choices, Done = () => true } };
            if (!TapsClick) all.RemoveAll(s => s.Title == "Slide around" || s.Title == "Tap normally" || s.Title == "Now tap hard" || s.Title == "Touch and hold");
            return all;
        }

        protected override string Praise { get { return index > 1 && index < Steps.Count - 1 ? "Got it." : ""; } }

        protected override void Completed()
        {
            S.Fits[Model.Name] = fit;
            Host.SetGestures(true);
            Host.Notice.Say("\uE73E", "Pen gestures are on");
        }

        // ---- measuring ----

        void FingerCheck()
        {
            // Wait until the pen really is away, or it would pass for a finger.
            if (fingerStart < 0)
            {
                if (Host.Now - fingerSeen < 0.8) { fingerText.Text = "Move the pen away first."; return; }
                fingerStart = Host.Now;
            }
            double left = 6 - (Host.Now - fingerStart);
            fingerText.Text = fingerSamples > 30 ? "It reacted. If that was your finger, everything here works with it too."
                : left > 0 ? "Slide your finger now...  " + Math.Ceiling(left)
                : "It only feels its pen, so the gestures are for the pen. You can rest your hand on it freely.";
        }

        void Slide(Sample s)
        {
            if (s.RawPressure > 0 && last.RawPressure > 0 && s.Time - last.Time < 0.05 && SignalStats.Distance(s, last) > 0.01) { slid += s.Time - last.Time; slides.Add(s.Pressure); }
        }

        void Tap(Sample s, List<double> into, int count)
        {
            if (s.RawPressure > 0)
            {
                if (!touching) { touching = true; start = s; peak = 0; }
                peak = Math.Max(peak, s.Pressure);
            }
            else if (touching)
            {
                touching = false;
                if (s.Time - start.Time > 0.01 && s.Time - start.Time < 0.6 && into.Count < count) into.Add(peak);
            }
        }

        void Hold(Sample s)
        {
            if (s.RawPressure > 0)
            {
                if (!touching) { touching = true; start = s; farthest = 0; }
                farthest = Math.Max(farthest, SignalStats.Distance(start, s));
                slides.Add(s.Pressure);     // resting is heavier than sliding for many people, and mustn't count as pressing hard
            }
            else if (touching)
            {
                touching = false;
                if (s.Time - start.Time > 0.35 && farthest < 2.5 && holds.Count < Holds) holds.Add(s.Time - start.Time);
            }
        }

        void Zoom(Sample s)
        {
            if (s.RawPressure == 0) { touching = false; return; }
            if (!touching) { touching = true; start = s; return; }
            if (start.X > 14 || last.RawPressure == 0) return;
            zoomed += Math.Abs(s.Y - last.Y);
            zoom.ScaleX = zoom.ScaleY = Math.Max(0.4, Math.Min(2.4, zoom.ScaleX * Math.Exp((last.Y - s.Y) / 30)));
        }

        /// <summary>Halfway between the hardest ordinary press and the lightest hard one, or nothing when they overlap.</summary>
        internal static GestureFit Learn(IList<double> slides, IList<double> soft, IList<double> hard)
        {
            var sorted = slides.OrderBy(p => p).ToList();
            double ordinary = Math.Max(sorted.Count == 0 ? 0 : sorted[(int)(sorted.Count * 0.98)], soft.Count == 0 ? 0 : soft.OrderBy(p => p).ElementAt(Math.Max(0, soft.Count - 2)));
            double firm = hard.Count == 0 ? 0 : hard.OrderBy(p => p).ElementAt(Math.Min(1, hard.Count - 1));     // one weak try doesn't spoil it
            return new GestureFit { Hard = firm > ordinary * 1.15 && firm - ordinary > 5 ? Math.Round(ordinary + (firm - ordinary) * 0.55, 1) : 0 };
        }

        // ---- showing ----

        UIElement Overview()
        {
            frame = null;
            return Centre(new StackPanel
            {
                Width = 480,
                Children = {
                    TapsClick ? Kit.Card(Kit.Row("Right click", "Tap hard, or touch and hold", null, "\uE962")) : Kit.Card(Kit.Row("Corners", "Tap a corner for an action you choose", null, "\uE744")),
                    Kit.Card(Kit.Row("Zoom", "Slide along the left edge", null, "\uE8A3")),
                    Kit.Card(Kit.Row("Scroll sideways", "Slide along the top edge", null, "\uE8AB")),
                    TapsClick ? Kit.Card(Kit.Row("Grab and drag", "Press harder while sliding", null, "\uE7C2")) : Kit.Card(Kit.Row("Gliding", "Scrolling carries on for a moment when you lift", null, "\uE74B")) }
            });
        }

        UIElement Shape()
        {
            frame = null;
            var shape = new Rectangle { Width = 90, Height = 90, RadiusX = 18, RadiusY = 18, RenderTransform = zoom, RenderTransformOrigin = new Point(0.5, 0.5) };
            shape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
            return Centre(shape);
        }

        UIElement Choices()
        {
            frame = null;
            fit = TapsClick ? Learn(slides, soft, hard) : Host.GestureFit ?? new GestureFit();
            bool clear = fit.Hard > 0 && soft.Count > 0;
            string pressure = clear ? "Hard is " + fit.Hard.ToString("0") + "% and up. Your normal taps reach " + soft.Max().ToString("0") + "%" : "Your hard and normal taps were too alike to tell apart, so this stays off";
            var stack = Kit.Stack(
                !TapsClick ? null : clear ? Kit.Switch("Tap hard to right-click", pressure, S.HardRight, v => S.HardRight = v) : Kit.Card(Kit.Row("Tap hard to right-click", pressure, null)),
                !TapsClick ? null : Kit.Switch("Touch and hold to right-click", "Keep still for half a second, then lift", S.HoldRight, v => S.HoldRight = v),
                clear ? Kit.Switch("Press hard to grab", "Press harder while touching to pick something up, lift to let go", S.HardGrab, v => S.HardGrab = v) : null,
                Kit.Switch("Zoom along the left edge", null, S.ZoomEdge, v => S.ZoomEdge = v),
                Kit.Switch("Scroll sideways along the top edge", null, S.SideEdge, v => S.SideEdge = v),
                Kit.Switch("Volume along the bottom edge", null, S.VolumeEdge, v => S.VolumeEdge = v),
                Kit.Switch("Scrolling glides to a stop", null, S.Coast, v => S.Coast = v));
            return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        /// <summary>For screenshots.</summary>
        internal void Pretend()
        {
            slides.AddRange(new[] { 20.0, 30, 38 });
            soft.AddRange(new[] { 28.0, 35, 39, 44, 41, 37 });
            hard.AddRange(new[] { 82.0, 90, 95, 99, 88 });
            zoomed = 30;
        }
    }
}
