using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>Draws pen strokes. Each part is a drawing of its own, so a moving pen doesn't make the window around it lay itself out again.</summary>
    abstract class InkView : FrameworkElement
    {
        readonly VisualCollection parts;

        protected InkView(int count)
        {
            parts = new VisualCollection(this);
            for (int i = 0; i < count; i++) parts.Add(new DrawingVisual());
            IsHitTestVisible = false;
        }

        protected override int VisualChildrenCount { get { return parts.Count; } }
        protected override Visual GetVisualChild(int index) { return parts[index]; }
        protected DrawingContext Open(int part) { return ((DrawingVisual)parts[part]).RenderOpen(); }

        protected static Pen Line(Brush brush, double width, double opacity)
        {
            if (opacity < 1) { brush = brush.Clone(); brush.Opacity = opacity; }
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }

        protected static void Curve(DrawingContext d, Pen pen, List<Point> points)
        {
            if (points.Count == 0) return;
            if (points.Count == 1) { d.DrawEllipse(pen.Brush, null, points[0], pen.Thickness / 2, pen.Thickness / 2); return; }
            var line = new StreamGeometry();
            using (var g = line.Open()) { g.BeginFigure(points[0], false, false); g.PolyLineTo(points.GetRange(1, points.Count - 1), true, true); }
            line.Freeze();
            d.DrawGeometry(null, pen, line);
        }

        protected void Write(DrawingContext d, string text, double x, double y, double size, string brush, double right, TextAlignment align = TextAlignment.Left)
        {
            if (text == "" || right - x < 10) return;
            var face = new Typeface((FontFamily)FindResource("Text"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Kit.Brush(brush), null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            t.MaxTextWidth = right - x;
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            t.TextAlignment = align;
            d.DrawText(t, new Point(x, y));
        }
    }

    /// <summary>The word being written, scaled to fit.</summary>
    class WordView : InkView
    {
        public WordView() : base(1) { }

        public void Draw(List<List<InkPoint>> ink)
        {
            using (var d = Open(0))
            {
                double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
                foreach (var s in ink) foreach (var p in s) { left = Math.Min(left, p.X); right = Math.Max(right, p.X); top = Math.Min(top, p.Y); bottom = Math.Max(bottom, p.Y); }
                if (left > right) return;
                // At least this many mm across, so the first letter doesn't fill the box and then shrink.
                double w = Math.Max(right - left, 25), h = Math.Max(bottom - top, 10), scale = Math.Min((Width - 12) / w, (Height - 12) / h);
                double x = (Width - (right - left) * scale) / 2, y = (Height - (bottom - top) * scale) / 2;
                foreach (var s in ink)
                {
                    double press = 0;
                    var points = new List<Point>(s.Count);
                    foreach (var p in s) { press += p.Pressure; points.Add(new Point(x + (p.X - left) * scale, y + (p.Y - top) * scale)); }
                    Curve(d, Line(Kit.Brush("Accent"), 1.8 + Math.Min(60, press / s.Count) / 60 * 2.4, 1), points);
                }
            }
        }
    }
}
