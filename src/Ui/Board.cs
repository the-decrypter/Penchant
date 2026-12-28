using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>The on-screen keyboard. It never takes focus, so typing goes to whatever was in use.</summary>
    class Board : Overlay
    {
        class Cap
        {
            public string Text, Shifted, Glyph;
            public double Width = 1;
            public Action Press;
            public bool Repeats, Dim;
            public Func<bool> Lit;
            public Border Face;
            public TextBlock Label;
        }

        const double KeyWidth = 58, KeyHeight = 46;

        readonly Host host;
        readonly Typing typing = new Typing();
        readonly List<Cap> caps = new List<Cap>();
        readonly StackPanel rows = new StackPanel();
        readonly StackPanel suggestions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        readonly ScaleTransform zoom = new ScaleTransform();
        readonly DispatcherTimer repeat = new DispatcherTimer();
        readonly HashSet<string> held = new HashSet<string>();      // Ctrl, Alt, Win, waiting for the next key
        Cap down;
        bool shift, lockShift, symbols;
        double shiftAt = -10;

        Settings S { get { return host.Engine.Settings; } }

        public Board(Host host) : base(true)
        {
            this.host = host;
            Title = "Penchant keyboard";
            SizeToContent = SizeToContent.WidthAndHeight;
            var root = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 8), LayoutTransform = zoom, Child = Kit.Stack(TopBar(), rows) };
            root.SetResourceReference(Border.BackgroundProperty, "Back");
            root.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Content = root;
            Build();
            repeat.Tick += delegate { repeat.Interval = TimeSpan.FromMilliseconds(45); if (down != null) Fire(down); else repeat.Stop(); };
            PreviewMouseLeftButtonUp += delegate { Let(); };
            MouseLeave += delegate { Let(); };
        }

        public void Open()
        {
            typing.Forget();
            held.Clear();
            shift = lockShift = symbols = false;
            zoom.ScaleX = zoom.ScaleY = S.KeyboardSize / 100;
            Build();
            Suggest();
            Show();
            Place();
            Opacity = 0;
            Fade(1, 110);
        }

        public void Dismiss() { Let(); host.Engine.Focus(null); Hide(); }

        void Place()
        {
            UpdateLayout();
            var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            double scale = Native.ScaleAt(screen.Left + 1, screen.Top + 1);
            int w = (int)Math.Ceiling(ActualWidth * scale), h = (int)Math.Ceiling(ActualHeight * scale), gap = (int)(12 * scale);
            int x = screen.Left + (screen.Width - w) / 2, y = S.KeyboardTop ? screen.Top + gap : screen.Bottom - h - gap;
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), x, y, 0, 0, 0x0011);
            host.Engine.Focus(S.KeyboardPen ? new ScreenArea(x, y, w, h) : (ScreenArea?)null);
        }

        // ---- layout ----

        UIElement TopBar()
        {
            var bar = new DockPanel { Height = 38, Margin = new Thickness(2, 0, 2, 4) };
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Tool("\uE720", "Type by voice", () => host.Dictate()));
            left.Children.Add(Tool("\uE767", "Read the selected text aloud", () => host.ReadAloud()));
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(Tool("\uE70F", "Tablet types directly, on or off", () => { S.KeyboardPen = !S.KeyboardPen; host.SaveSoon(); Place(); host.Notice.Say("\uE70F", S.KeyboardPen ? "The tablet is the keyboard" : "The pen moves freely"); }));
            right.Children.Add(Tool("\uE8CB", "Move to the top or bottom", () => { S.KeyboardTop = !S.KeyboardTop; host.SaveSoon(); Place(); }));
            right.Children.Add(Tool("\uE8BB", "Close", Dismiss));
            DockPanel.SetDock(left, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(left);
            bar.Children.Add(right);
            bar.Children.Add(suggestions);
            return bar;
        }

        static UIElement Tool(string glyph, string name, Action click)
        {
            var b = new Button { Style = Kit.Find("Quiet"), Content = Kit.Icon(glyph, 15), Width = 44, HorizontalContentAlignment = HorizontalAlignment.Center, Focusable = false };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += delegate { click(); };
            return b;
        }

        void Build()
        {
            caps.Clear();
            rows.Children.Clear();
            Row(Letters("1234567890", "!@#$%^&*()"), Do("\uE750", 1.5, Erase, true));
            if (symbols)
            {
                Row(Special("Esc", "Esc", 1), Letters("-=[]\\;/`", null), Letters("+", null), Special("Del", "Delete", 1.5, true));
                Row(Special("Tab", "Tab", 1.25), Letters("{}|:\"'<>_", null), Special("Enter", "Enter", 1.75, false, "\uE751"));
                Row(Special("Home", "Home", 1.25), Special("End", "End", 1.25), Special("PgUp", "PageUp", 1.25, true), Special("PgDn", "PageDown", 1.25, true), Letters("~\u20AC\u00A3\u00B0\u2026\u2014", null), Do("\u25B2", 0.5, () => { }, false));
            }
            else
            {
                Row(Letters("qwertyuiop", null), Special("Del", "Delete", 1.5, true));
                Row(Letters("asdfghjkl'", null), Special("Enter", "Enter", 1.5, false, "\uE751"));
                Row(Shift(), Letters("zxcvbnm", null), Letters(",.?", "<>!"), Special("", "Up", 1, true, "\uE70E"));
            }
            Row(Toggle(symbols ? "abc" : "&123", 1.5, () => { symbols = !symbols; Build(); }, () => symbols), Modifier("Ctrl"), Modifier("Win"), Modifier("Alt"),
                new[] { new Cap { Text = " ", Width = 4, Press = () => Send(" "), Repeats = true } }, Special("", "Left", 1, true, "\uE76B"), Special("", "Down", 1, true, "\uE70D"), Special("", "Right", 1, true, "\uE76C"));
            Paint();
        }

        void Row(params Cap[][] groups)
        {
            var grid = new Grid { Width = KeyWidth * 11.5, Height = KeyHeight };
            foreach (var group in groups)
                foreach (var cap in group)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cap.Width, GridUnitType.Star) });
                    var c = cap;
                    c.Label = c.Glyph == null ? Kit.Text(c.Text, c.Text.Length > 1 ? 13 : 18) : Kit.Icon(c.Glyph, 15);
                    c.Label.HorizontalAlignment = HorizontalAlignment.Center;
                    c.Label.VerticalAlignment = VerticalAlignment.Center;
                    c.Face = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(2), Child = c.Label };
                    // The gaps between keys belong to the nearest key.
                    var hit = new Border { Background = Brushes.Transparent, Child = c.Face };
                    hit.MouseLeftButtonDown += delegate { Push(c); };
                    hit.MouseEnter += delegate { Tint(c, true); };
                    hit.MouseLeave += delegate { Tint(c, false); };
                    Grid.SetColumn(hit, grid.ColumnDefinitions.Count - 1);
                    grid.Children.Add(hit);
                    caps.Add(c);
                }
            rows.Children.Add(grid);
        }

        Cap[] Letters(string plain, string shifted)
        {
            var list = new Cap[plain.Length];
            for (int i = 0; i < plain.Length; i++)
            {
                var c = new Cap { Text = plain[i].ToString(), Shifted = shifted != null ? shifted[i].ToString() : plain[i].ToString().ToUpper() };
                c.Press = () => Send(shift || lockShift ? c.Shifted : c.Text);
                list[i] = c;
            }
            return list;
        }

        Cap[] Special(string label, string key, double width, bool repeats = false, string glyph = null)
        {
            return new[] { new Cap { Text = label, Glyph = glyph, Width = width, Repeats = repeats, Dim = true, Press = () => { typing.Forget(); if (key == "Enter") typing.Type("\n"); Combo(key); } } };
        }

        Cap[] Do(string glyph, double width, Action press, bool repeats) { return new[] { new Cap { Text = "", Glyph = glyph, Width = width, Press = press, Repeats = repeats, Dim = true } }; }
        Cap[] Toggle(string label, double width, Action press, Func<bool> lit) { return new[] { new Cap { Text = label, Width = width, Press = press, Lit = lit, Dim = true } }; }
        Cap[] Modifier(string name) { return Toggle(name, 1, () => { if (!held.Remove(name)) held.Add(name); }, () => held.Contains(name)); }

        Cap[] Shift()
        {
            return new[] { new Cap { Text = "", Glyph = "\uE752", Width = 1.5, Dim = true, Lit = () => shift || lockShift, Press = () =>
            {
                bool twice = host.Now - shiftAt < 0.4;
                shiftAt = host.Now;
                if (lockShift) { lockShift = shift = false; }
                else if (twice) { lockShift = true; shift = false; }
                else shift = !shift;
            } } };
        }

        // ---- pressing ----

        void Push(Cap c)
        {
            down = c;
            Fire(c);
            if (down == null) return;
            c.Face.RenderTransformOrigin = new Point(0.5, 0.5);
            c.Face.RenderTransform = new ScaleTransform(0.93, 0.93);
            if (!c.Repeats) return;
            repeat.Interval = TimeSpan.FromMilliseconds(420);
            repeat.Start();
        }

        void Let()
        {
            repeat.Stop();
            if (down != null) down.Face.RenderTransform = null;
            down = null;
        }

        void Fire(Cap c)
        {
            c.Press();
            Suggest();
            Paint();
        }

        void Send(string text)
        {
            if (held.Count > 0) { typing.Forget(); Combo(text == " " ? "Space" : text.ToUpper()); return; }
            InputSender.Text(text);
            typing.Type(text);
            shift = typing.WantsCapital;
        }

        void Combo(string key)
        {
            string all = (held.Contains("Win") ? "Win+" : "") + (held.Contains("Ctrl") ? "Ctrl+" : "") + (held.Contains("Alt") ? "Alt+" : "") + (shift || lockShift ? "Shift+" : "") + key;
            InputSender.Keys(all, true);
            InputSender.Keys(all, false);
            held.Clear();
            shift = false;
        }

        void Erase()
        {
            if (held.Count > 0) { typing.Forget(); Combo("Backspace"); return; }
            InputSender.Keys("Backspace", true);
            InputSender.Keys("Backspace", false);
            typing.Backspace();
        }

        void Suggest()
        {
            suggestions.Children.Clear();
            if (!S.Suggestions) return;
            foreach (string word in typing.Suggest(4))
            {
                string w = word;
                var b = new Button { Style = Kit.Find("Quiet"), Content = Kit.Text(w, 15), Padding = new Thickness(16, 6, 16, 6), Focusable = false };
                b.Click += delegate
                {
                    // Retype the ending only, unless the capitals differ.
                    string start = typing.Word;
                    if (w.StartsWith(start, StringComparison.Ordinal)) InputSender.Text(w.Substring(start.Length) + " ");
                    else
                    {
                        for (int i = 0; i < start.Length; i++) { InputSender.Keys("Backspace", true); InputSender.Keys("Backspace", false); }
                        InputSender.Text(w + " ");
                    }
                    typing.Forget();
                    Suggest();
                };
                suggestions.Children.Add(b);
            }
        }

        void Paint()
        {
            bool upper = shift || lockShift;
            foreach (var c in caps)
            {
                if (c.Shifted != null) c.Label.Text = upper ? c.Shifted : c.Text;
                Tint(c, c.Face.IsMouseOver);
            }
        }

        static void Tint(Cap c, bool over)
        {
            bool lit = c.Lit != null && c.Lit();
            c.Face.SetResourceReference(Border.BackgroundProperty, lit ? "Accent" : over ? "ControlHover" : c.Dim ? "Card" : "Control");
            c.Label.SetResourceReference(TextBlock.ForegroundProperty, lit ? "AccentFg" : "Fg");
        }

        /// <summary>Where a key is on the screen. For tests.</summary>
        internal Point Find(string key)
        {
            var c = caps.Find(x => key == "shift" ? x.Glyph == "\uE752" : key == "erase" ? x.Glyph == "\uE750" : x.Text == key);
            return c.Face.PointToScreen(new Point(c.Face.ActualWidth / 2, c.Face.ActualHeight / 2));
        }

        /// <summary>For screenshots.</summary>
        internal void Pretend(string typed) { typing.Type(typed); Suggest(); }
    }
}
