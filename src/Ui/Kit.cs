using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>The few building blocks every page is made from.</summary>
    static class Kit
    {
        public static Brush Brush(string key) { return (Brush)Application.Current.Resources[key]; }

        public static TextBlock Text(string text, double size = 14, string brush = "Fg", bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        public static TextBlock Heading(string text)
        {
            var t = Text(text, 13, "Fg", true);
            t.Margin = new Thickness(4, 14, 0, 6);
            return t;
        }

        public static TextBlock Note(string text)
        {
            var t = Text(text, 12, "FgDim");
            t.Margin = new Thickness(4, 4, 4, 8);
            return t;
        }

        public static TextBlock Icon(string glyph, double size = 16)
        {
            var t = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            return t;
        }

        public static StackPanel Stack(params UIElement[] children)
        {
            var s = new StackPanel();
            foreach (var c in children) if (c != null) s.Children.Add(c);
            return s;
        }

        public static Border Card(params UIElement[] children)
        {
            var b = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 4), Child = Stack(children) };
            b.SetResourceReference(Border.BackgroundProperty, "Card");
            b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            return b;
        }

        /// <summary>Label (and optional small print) on the left, a control on the right.</summary>
        public static DockPanel Row(string title, string detail, UIElement control, string icon = null)
        {
            var row = new DockPanel { LastChildFill = true };
            if (control != null)
            {
                DockPanel.SetDock(control, Dock.Right);
                ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(control);
            }
            if (icon != null)
            {
                var glyph = Icon(icon);
                glyph.Margin = new Thickness(2, 0, 14, 0);
                row.Children.Add(glyph);
            }
            var text = Stack(Text(title));
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 0, 10, 0);
            if (!string.IsNullOrEmpty(detail)) text.Children.Add(Text(detail, 12, "FgDim"));
            row.Children.Add(text);
            return row;
        }

        public static Border Switch(string title, string detail, bool value, Action<bool> set)
        {
            var box = new CheckBox { IsChecked = value, Style = Find("Switch") };
            box.Click += delegate { set(box.IsChecked == true); };
            System.Windows.Automation.AutomationProperties.SetName(box, title);
            return Card(Row(title, detail, box));
        }

        public static Border Slide(string title, string detail, double min, double max, double step, string format, double value, Action<double> set)
        {
            var number = Text("", 13, "FgDim");
            var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5, Margin = new Thickness(0, 6, 0, 0) };
            slider.Value = value;
            number.Text = slider.Value.ToString(format);
            slider.ValueChanged += delegate { number.Text = slider.Value.ToString(format); set(slider.Value); };
            System.Windows.Automation.AutomationProperties.SetName(slider, title);
            return Card(Row(title, detail, number), slider);
        }

        public static ComboBox Combo(object[] items, int selected, Action<int> set)
        {
            var c = new ComboBox { ItemsSource = items, SelectedIndex = selected, MinWidth = 120 };
            c.SelectionChanged += delegate { set(c.SelectedIndex); };
            return c;
        }

        public static Border Choice(string title, string detail, object[] items, int selected, Action<int> set)
        {
            var c = Combo(items, selected, set);
            System.Windows.Automation.AutomationProperties.SetName(c, title);
            c.MaxWidth = 190;
            return Card(Row(title, detail, c));
        }

        public static Button Button(string text, Action click, bool accent = false)
        {
            var b = new Button { Content = text };
            if (accent) b.Style = Find("AccentButton");
            b.Click += delegate { click(); };
            return b;
        }

        /// <summary>A card you can click to go somewhere.</summary>
        public static Border Link(string icon, string title, string detail, Action click)
        {
            var chevron = Icon("\uE76C", 11);
            var b = new Button { Style = Find("Quiet"), Content = Row(title, detail, chevron, icon), Padding = new Thickness(12, 10, 12, 10) };
            b.Click += delegate { click(); };
            var card = Card(b);
            card.Padding = new Thickness(0);
            return card;
        }

        public static StackPanel Buttons(params UIElement[] buttons)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 8) };
            foreach (FrameworkElement b in buttons) { b.Margin = new Thickness(0, 0, 8, 0); s.Children.Add(b); }
            return s;
        }

        public static Style Find(string key) { return (Style)Application.Current.Resources[key]; }

        /// <summary>Type a shortcut, or press Record and then the keys.</summary>
        public static UIElement Shortcut(string value, Action<string> set)
        {
            var box = new TextBox { Text = value, MinWidth = 150 };
            var record = new Button { Content = "Record", Margin = new Thickness(6, 0, 0, 0) };
            bool recording = false;
            Action stop = delegate { recording = false; record.Content = "Record"; };
            box.TextChanged += delegate
            {
                bool valid = box.Text.Trim().Length == 0 || InputSender.Parse(box.Text) != null;
                box.SetResourceReference(Control.ForegroundProperty, valid ? "Fg" : "Bad");
                if (valid) set(box.Text.Trim());
            };
            record.Click += delegate { recording = !recording; record.Content = recording ? "Press keys" : "Record"; box.Focus(); };
            box.LostKeyboardFocus += delegate { stop(); };
            box.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (!recording) return;
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key >= Key.LeftShift && key <= Key.RightAlt || key == Key.LWin || key == Key.RWin) return;
                box.Text = Describe(key);
                stop();
            };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(record, Dock.Right);
            row.Children.Add(record);
            row.Children.Add(box);
            return row;
        }

        static string Describe(Key key)
        {
            var m = Keyboard.Modifiers;
            string name = ((System.Windows.Forms.Keys)KeyInterop.VirtualKeyFromKey(key)).ToString();
            if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name.Substring(1);
            if (name == "Return") name = "Enter";
            if (name == "Back") name = "Backspace";
            if (name == "Escape") name = "Esc";
            bool win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
            return (win ? "Win+" : "") + ((m & ModifierKeys.Control) != 0 ? "Ctrl+" : "") + ((m & ModifierKeys.Alt) != 0 ? "Alt+" : "") + ((m & ModifierKeys.Shift) != 0 ? "Shift+" : "") + name;
        }
    }
}
