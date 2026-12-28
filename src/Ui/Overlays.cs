using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>A window that floats above everything and never takes focus. Unless it is clickable, clicks go straight through.</summary>
    class Overlay : Window
    {
        readonly bool clickable;

        public Overlay(bool clickable = false)
        {
            this.clickable = clickable;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = clickable;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(FontFamilyProperty, "Text");
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(handle, clickable);
            if (clickable) HwndSource.FromHwnd(handle).AddHook(StayInactive);
        }

        static IntPtr StayInactive(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x0021) return IntPtr.Zero;      // WM_MOUSEACTIVATE
            handled = true;
            return new IntPtr(3);                           // MA_NOACTIVATE
        }

        /// <summary>Centres the window on a screen pixel, keeping it on that monitor.</summary>
        protected void CentreOn(int x, int y)
        {
            double scale = Native.ScaleAt(x, y);
            int w = (int)(Width * scale), h = (int)(Height * scale);
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).Bounds;
            int left = Math.Max(area.Left, Math.Min(area.Right - w, x - w / 2)), top = Math.Max(area.Top, Math.Min(area.Bottom - h, y - h / 2));
            Native.SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), new IntPtr(-1), left, top, 0, 0, 0x0011);
        }

        protected void Fade(double to, int ms, Action done = null)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            if (done != null) a.Completed += delegate { done(); };
            BeginAnimation(OpacityProperty, a);
        }
    }

    /// <summary>The circle menu.</summary>
    class MenuOverlay : Overlay
    {
        readonly Canvas canvas = new Canvas();
        readonly List<Path> slices = new List<Path>();
        readonly List<TextBlock> labels = new List<TextBlock>();
        readonly ScaleTransform zoom = new ScaleTransform();
        TextBlock middle;

        public MenuOverlay()
        {
            Content = canvas;
            canvas.RenderTransform = zoom;
            canvas.RenderTransformOrigin = new Point(0.5, 0.5);
        }

        public void Present(int x, int y, List<MenuEntry> entries, double size, int selected)
        {
            if (!IsVisible)
            {
                Build(entries, 260 * size / 100);
                CentreOn(x, y);
                Opacity = 1;
                Show();
                var grow = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase() };
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
            for (int i = 0; i < slices.Count; i++)
            {
                slices[i].Fill = Kit.Brush(i == selected ? "Accent" : "Menu");
                labels[i].Foreground = Kit.Brush(i == selected ? "AccentFg" : "Fg");
            }
            middle.Text = selected < 0 ? "Cancel" : "";
        }

        void Build(List<MenuEntry> entries, double size)
        {
            Width = Height = canvas.Width = canvas.Height = size;
            canvas.Children.Clear();
            slices.Clear();
            labels.Clear();
            double c = size / 2, outer = c - 2, inner = size * 0.15, step = 2 * Math.PI / entries.Count;
            for (int i = 0; i < entries.Count; i++)
            {
                double from = i * step - step / 2, to = from + step, gap = 1.5;
                var slice = new Path { Data = Slice(c, inner, outer, from + gap / outer, to - gap / outer, from + gap / inner, to - gap / inner), Stroke = Kit.Brush("Stroke"), StrokeThickness = 1, Opacity = 0.97 };
                canvas.Children.Add(slice);
                slices.Add(slice);
            }
            for (int i = 0; i < entries.Count; i++) labels.Add(Label(entries[i].Label, c + Math.Sin(i * step) * outer * 0.67, c - Math.Cos(i * step) * outer * 0.67, size * 0.25));
            middle = Label("", c, c, inner * 2);
            middle.Foreground = Kit.Brush("Fg");
        }

        TextBlock Label(string text, double x, double y, double width)
        {
            var t = Kit.Text(text, 12.5);
            t.Width = width;
            t.TextAlignment = TextAlignment.Center;
            t.Measure(new Size(width, 200));
            if (text.Length == 0) t.Height = 17;
            Canvas.SetLeft(t, x - width / 2);
            Canvas.SetTop(t, y - Math.Max(17, t.DesiredSize.Height) / 2);
            canvas.Children.Add(t);
            return t;
        }

        static Geometry Slice(double c, double inner, double outer, double from, double to, double innerFrom, double innerTo)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(At(c, outer, from), true, true);
                s.ArcTo(At(c, outer, to), new Size(outer, outer), 0, to - from > Math.PI, SweepDirection.Clockwise, true, true);
                s.LineTo(At(c, inner, innerTo), true, true);
                s.ArcTo(At(c, inner, innerFrom), new Size(inner, inner), 0, innerTo - innerFrom > Math.PI, SweepDirection.Counterclockwise, true, true);
            }
            g.Freeze();
            return g;
        }

        internal static Point At(double c, double radius, double angle) { return new Point(c + Math.Sin(angle) * radius, c - Math.Cos(angle) * radius); }
    }

    /// <summary>A short arc beside the cursor on the side where the tablet is about to end.</summary>
    class EdgeOverlay : Overlay
    {
        readonly Canvas canvas = new Canvas();
        readonly DispatcherTimer linger = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        Edges shown;

        public EdgeOverlay()
        {
            Content = canvas;
            Opacity = 0;
            linger.Tick += delegate { linger.Stop(); Vanish(); };
        }

        public void Present(int x, int y, Edges edges, double size)
        {
            linger.Stop();
            if (edges == Edges.None) { if (shown != Edges.None) Vanish(); return; }
            if (edges != shown || Width != 64 * size / 100) Draw(edges, 64 * size / 100);
            CentreOn(x, y);
            if (!IsVisible) Show();
            if (shown == Edges.None) Fade(1, 90);
            shown = edges;
            if ((edges & Edges.PenLost) != 0) linger.Start();
        }

        void Vanish() { shown = Edges.None; Fade(0, 160); }

        void Draw(Edges edges, double size)
        {
            Width = Height = size;
            canvas.Children.Clear();
            var brush = Kit.Brush((edges & Edges.PenLost) != 0 ? "Bad" : "Caution");
            if ((edges & Edges.Top) != 0) Arc(size, 0, brush);
            if ((edges & Edges.Right) != 0) Arc(size, Math.PI / 2, brush);
            if ((edges & Edges.Bottom) != 0) Arc(size, Math.PI, brush);
            if ((edges & Edges.Left) != 0) Arc(size, Math.PI * 1.5, brush);
        }

        void Arc(double size, double middle, Brush brush)
        {
            double c = size / 2, r = c - 5;
            foreach (bool outline in new[] { true, false })     // dark edge first, so it shows on any background
            {
                var figure = new PathFigure { StartPoint = MenuOverlay.At(c, r, middle - 0.6) };
                figure.Segments.Add(new ArcSegment(MenuOverlay.At(c, r, middle + 0.6), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
                canvas.Children.Add(new Path
                {
                    Data = new PathGeometry(new[] { figure }), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    StrokeThickness = outline ? 7 : 4.5, Stroke = outline ? new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)) : brush
                });
            }
        }
    }

    /// <summary>One word beside the cursor while a pen gesture is under way.</summary>
    class HintOverlay : Overlay
    {
        readonly TextBlock text = Kit.Text("", 12.5, "AccentFg", true);

        public HintOverlay()
        {
            Width = 260; Height = 110;
            Opacity = 0;
            var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 5), Child = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            pill.SetResourceReference(Border.BackgroundProperty, "Accent");
            Content = pill;
        }

        public void Present(int x, int y, string word)
        {
            if (word == "") { if (IsVisible) Fade(0, 120); return; }
            text.Text = word;
            CentreOn(x, y);
            if (!IsVisible) Show();
            Fade(1, 70);
        }
    }

    /// <summary>A line of text above the taskbar, like the volume pop-up. No sound, no notification centre, gone in two seconds.</summary>
    class Notice : Overlay
    {
        readonly TextBlock icon = Kit.Icon("", 15), text = Kit.Text("", 13);
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Border pill;

        public Notice()
        {
            SizeToContent = SizeToContent.WidthAndHeight;
            Opacity = 0;
            icon.Margin = new Thickness(0, 0, 10, 0);
            text.MaxWidth = 380;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(icon);
            row.Children.Add(text);
            pill = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 10, 18, 10), Child = row };
            pill.SetResourceReference(Border.BackgroundProperty, "Menu");
            pill.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Content = pill;
            timer.Tick += delegate { timer.Stop(); Fade(0, 220, delegate { if (!timer.IsEnabled) Hide(); }); };
        }

        public void Say(string glyph, string message, double seconds = 2)
        {
            icon.Text = glyph;
            text.Text = message;
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            double scale = Native.ScaleAt(area.Left + 1, area.Top + 1);
            int w = (int)(pill.DesiredSize.Width * scale), h = (int)(pill.DesiredSize.Height * scale);
            if (!IsVisible) Show();
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), area.Left + (area.Width - w) / 2, area.Bottom - h - (int)(14 * scale), 0, 0, 0x0011);
            Fade(1, 140);
            timer.Stop();
            timer.Interval = TimeSpan.FromSeconds(seconds);
            timer.Start();
        }
    }
}
