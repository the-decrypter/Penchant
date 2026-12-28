using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Penchant.Core;
using Penchant.Tablets;

namespace Penchant.Ui
{
    /// <summary>A guide made of steps you do with the pen. The tutorial and the setups for the experiments are all built on it.</summary>
    abstract class StepWindow : GuideWindow
    {
        protected class Step
        {
            public string Title, Text;
            public Func<UIElement> Show;
            public Action<Sample> Sample;
            public Action<int, bool> Input;
            public Func<bool> Done;
            public Action Leave;
            public bool Taps;       // tapping is part of the step, so it shouldn't also press what's under the cursor
            public bool Needed;     // can't be skipped
        }

        protected List<Step> Steps;
        protected Action Watch, frame;
        protected readonly ContentControl stage = new ContentControl();
        protected int index = -1;
        protected double shownAt;
        protected Sample last;

        readonly TextBlock title = Kit.Text("", 24, "Fg", true), text = Kit.Text("", 14, "FgDim"), feedback = Kit.Text("", 14, "Good");
        readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Button next, back, skip;
        readonly string finish;

        protected TabletModel Model { get { return Host.Tablet.Model ?? TabletModel.Unknown; } }
        protected Settings S { get { return Host.Engine.Settings; } }

        protected StepWindow(Host host, string name, string leave, string finish) : base(host, name, 700, 560)
        {
            this.finish = finish;
            next = Kit.Button("Next", Next, true);
            back = Kit.Button("Back", () => Show(index - 1));
            skip = Kit.Button(leave, Close);
            next.Margin = back.Margin = new Thickness(8, 0, 0, 0);

            var bar = new DockPanel { Margin = new Thickness(28, 12, 28, 22), LastChildFill = false };
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            bar.Children.Add(skip);
            dots.Margin = new Thickness(20, 0, 0, 0);
            bar.Children.Add(dots);
            bar.Children.Add(next);
            bar.Children.Add(back);

            var root = new DockPanel();
            var top = Kit.Stack(title, text);
            top.Margin = new Thickness(28, 24, 28, 0);
            text.Margin = new Thickness(0, 6, 0, 0);
            feedback.Margin = new Thickness(28, 0, 28, 0);
            feedback.Height = 22;
            stage.Margin = new Thickness(28, 14, 28, 8);
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bar, Dock.Bottom);
            DockPanel.SetDock(feedback, Dock.Bottom);
            foreach (UIElement e in new UIElement[] { top, bar, feedback, stage }) root.Children.Add(e);
            Content = root;
        }

        protected virtual void Rebuild() { }
        protected virtual void Completed() { }
        protected virtual string Praise { get { return "Got it."; } }

        internal void Show(int i)
        {
            if (index >= 0 && Steps[index].Leave != null) Steps[index].Leave();
            index = i;
            shownAt = Host.Now;
            var step = Steps[i];
            title.Text = step.Title;
            text.Text = step.Text;
            stage.Content = step.Show();
            back.Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
            skip.Visibility = i == Steps.Count - 1 ? Visibility.Collapsed : Visibility.Visible;
            dots.Children.Clear();
            for (int d = 0; d < Steps.Count; d++)
            {
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0) };
                dot.SetResourceReference(Shape.FillProperty, d == i ? "Accent" : "Groove");
                dot.Opacity = d <= i ? 1 : 0.4;
                dots.Children.Add(dot);
            }
            OnFrame();
        }

        void Next()
        {
            Rebuild();
            if (index < Steps.Count - 1) { Show(index + 1); return; }
            Completed();
            Close();
        }

        protected override void OnFrame()
        {
            if (index < 0) return;
            bool done = Steps[index].Done();
            // Give up after a while, so someone with only a pen can always reach the buttons.
            Host.Engine.MuteTip = Steps[index].Taps && !done && Host.Now - shownAt < 25;
            next.Content = index == Steps.Count - 1 ? finish : done || index == 0 ? "Next" : Steps[index].Needed ? "Waiting for you" : "Skip this";
            next.IsEnabled = done || index != 0 && !Steps[index].Needed;
            feedback.Text = done ? Praise : "";
            if (frame != null) frame();
        }

        protected override void OnSample(Sample s)
        {
            if (Steps[index].Sample != null) Steps[index].Sample(s);
            last = s;
        }

        protected override void OnInput(int input, bool down) { if (Steps[index].Input != null) Steps[index].Input(input, down); }

        // ---- things to show ----

        protected UIElement Bar(Func<double> value)
        {
            var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            var groove = new Border { Width = 380, Height = 6, CornerRadius = new CornerRadius(3), Child = fill };
            groove.SetResourceReference(Border.BackgroundProperty, "Control");
            frame = () => fill.Width = Math.Max(0, Math.Min(1, value())) * 380;
            return Centre(groove);
        }

        protected UIElement Counter(int count, Func<int> value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < count; i++) row.Children.Add(new Ellipse { Width = 34, Height = 34, Margin = new Thickness(9), StrokeThickness = 2 });
            frame = delegate
            {
                if (Watch != null) Watch();
                for (int i = 0; i < count; i++)
                {
                    var circle = (Ellipse)row.Children[i];
                    circle.SetResourceReference(Shape.StrokeProperty, i < value() ? "Accent" : "Groove");
                    if (i < value()) circle.SetResourceReference(Shape.FillProperty, "Accent"); else circle.Fill = null;
                }
            };
            return Centre(row);
        }

        protected static UIElement Option(string glyph, string name, string detail, bool on, Action click)
        {
            var icon = Kit.Icon(glyph, 26);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(0, 4, 0, 12);
            var button = new Button { Style = Kit.Find("Quiet"), Width = 260, Height = 170, Padding = new Thickness(16), VerticalContentAlignment = VerticalAlignment.Top, Content = Kit.Stack(icon, Kit.Text(name, 15, "Fg", true), Kit.Text(detail, 13, "FgDim")) };
            button.Click += delegate { click(); };
            var card = Kit.Card();
            card.Child = button;
            card.Padding = new Thickness(0);
            card.Margin = new Thickness(6);
            card.BorderThickness = new Thickness(on ? 2 : 1);
            if (on) { card.SetResourceReference(Border.BorderBrushProperty, "Accent"); icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }
            return card;
        }

        protected static void Line(Grid grid, string name, string why, string[] values, int picked, bool head)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Kit.Stack(Kit.Text(name, 13.5), why == null ? null : Kit.Text(why, 11.5, "FgDim"));
            label.Margin = new Thickness(4, 5, 0, 5);
            Grid.SetRow(label, r);
            grid.Children.Add(label);
            for (int i = 0; i < values.Length; i++)
            {
                var v = Kit.Text(values[i], head ? 13 : 14.5, i == picked ? "Fg" : "FgDim", i == picked);
                v.HorizontalAlignment = HorizontalAlignment.Center;
                v.VerticalAlignment = VerticalAlignment.Center;
                if (head) v.Margin = new Thickness(0, 9, 0, 4);
                Grid.SetRow(v, r);
                Grid.SetColumn(v, i + 1);
                grid.Children.Add(v);
            }
        }

        protected static UIElement Centre(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
    }
}
