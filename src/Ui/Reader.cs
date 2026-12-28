using System;
using System.Linq;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>Reads text aloud with the voices in Windows, following along word by word. Nothing leaves the PC.</summary>
    class Reader : Overlay
    {
        readonly Host host;
        readonly TextBlock text = Kit.Text("", 17);
        readonly TextBlock playIcon = Kit.Icon("\uE769", 15);
        readonly Border progress = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left };
        const double TextWidth = 460;

        internal static bool Silent = false;    // for tests

        SpeechSynthesizer voice;
        string all = "";
        int from, at, session;     // session: ignore events from speech that was already cancelled

        Settings S { get { return host.Engine.Settings; } }

        public Reader(Host host) : base(true)
        {
            this.host = host;
            Title = "Penchant reader";
            SizeToContent = SizeToContent.WidthAndHeight;
            progress.SetResourceReference(Border.BackgroundProperty, "Accent");
            text.Width = TextWidth;
            text.MinHeight = 48;
            text.LineHeight = 24;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(Tool(Kit.Text("Slower", 13), () => ChangeSpeed(-1)));
            buttons.Children.Add(Tool(Kit.Text("Faster", 13), () => ChangeSpeed(1)));
            buttons.Children.Add(Tool(Kit.Icon("\uE72C", 14), () => Speak(0)));
            buttons.Children.Add(Tool(playIcon, PlayPause));
            buttons.Children.Add(Tool(Kit.Icon("\uE8BB", 13), Stop));
            var pill = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(18, 14, 12, 10), Child = Kit.Stack(text, progress, buttons) };
            progress.Margin = new Thickness(0, 10, 0, 0);
            pill.SetResourceReference(Border.BackgroundProperty, "Back");
            pill.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Content = pill;
        }

        static Button Tool(UIElement content, Action click)
        {
            var b = new Button { Style = Kit.Find("Quiet"), Content = content, Padding = new Thickness(11, 7, 11, 7), Focusable = false };
            b.Click += delegate { click(); };
            return b;
        }

        public static string[] Voices()
        {
            try { using (var s = new SpeechSynthesizer()) return s.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).ToArray(); }
            catch (PlatformNotSupportedException) { return new string[0]; }     // no speech in some slimmed-down Windows installs
        }

        public void Read(string what)
        {
            all = string.Join(" ", what.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (all.Length == 0) return;
            at = 0;
            Highlight(0, 0);
            Show();
            Place();
            Opacity = 0;
            Fade(1, 120);
            Speak(0);
        }

        void Place()
        {
            UpdateLayout();
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            double scale = Native.ScaleAt(area.Left + 1, area.Top + 1);
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), area.Left + (area.Width - (int)(ActualWidth * scale)) / 2, area.Top + (int)(16 * scale), 0, 0, 0x0011);
        }

        void Speak(int start)
        {
            Silence();
            int mine = ++session;
            from = start;
            try
            {
                voice = new SpeechSynthesizer { Rate = (int)Math.Max(-10, Math.Min(10, S.VoiceSpeed)) };
                if (S.Voice != "" && voice.GetInstalledVoices().Any(v => v.Enabled && v.VoiceInfo.Name == S.Voice)) voice.SelectVoice(S.Voice);
                if (Silent) voice.SetOutputToNull(); else voice.SetOutputToDefaultAudioDevice();
                voice.SpeakProgress += (s, e) => Dispatcher.BeginInvoke((Action)delegate { if (mine == session) Highlight(from + e.CharacterPosition, e.CharacterCount); });
                voice.SpeakCompleted += (s, e) => Dispatcher.BeginInvoke((Action)delegate { if (mine == session && !e.Cancelled) Finished(); });
                voice.SpeakAsync(all.Substring(start));
                playIcon.Text = "\uE769";
            }
            catch (Exception ex)
            {
                if (!(ex is PlatformNotSupportedException || ex is InvalidOperationException || ex is ArgumentException)) throw;
                Stop();
                host.Notice.Say("\uE767", "Windows has no voice installed, or no speaker is connected.", 4);
            }
        }

        void Highlight(int start, int length)
        {
            at = Math.Min(start, all.Length);
            length = Math.Min(length, all.Length - at);
            // Show about two lines, starting at the sentence being read.
            int first = at;
            while (first > 0 && at - first < 110 && !(first > 1 && ".!?".IndexOf(all[first - 2]) >= 0 && all[first - 1] == ' ')) first--;
            if (at - first >= 110) while (first < at && all[first - 1] != ' ') first++;
            int last = Math.Min(all.Length, first + 150);
            text.Inlines.Clear();
            Add(all.Substring(first, at - first), "FgDim", false);
            Add(all.Substring(at, length), "Accent", true);
            if (last > at + length) Add(all.Substring(at + length, last - at - length) + (last < all.Length ? "\u2026" : ""), "Fg", false);
            progress.Width = TextWidth * (at + length) / Math.Max(1, all.Length);
        }

        void Add(string s, string brush, bool bold)
        {
            var run = new Run(s) { FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            run.SetResourceReference(TextElement.ForegroundProperty, brush);
            text.Inlines.Add(run);
        }

        void PlayPause()
        {
            if (voice == null) { Speak(at >= all.Length - 1 ? 0 : at); return; }
            if (voice.State == SynthesizerState.Paused) { voice.Resume(); playIcon.Text = "\uE769"; }
            else { voice.Pause(); playIcon.Text = "\uE768"; }
        }

        void ChangeSpeed(int by)
        {
            S.VoiceSpeed = Math.Max(-5, Math.Min(5, S.VoiceSpeed + by));
            host.SaveSoon();
            Speak(at);
        }

        void Finished()
        {
            int mine = session;
            playIcon.Text = "\uE768";
            at = all.Length;
            Silence();
            var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            wait.Tick += delegate { wait.Stop(); if (mine == session) Fade(0, 200, delegate { if (mine == session) Hide(); }); };
            wait.Start();
        }

        void Silence()
        {
            if (voice == null) return;
            if (voice.State == SynthesizerState.Paused) voice.Resume();     // a paused voice can't be cancelled
            voice.SpeakAsyncCancelAll();
            voice.Dispose();
            voice = null;
        }

        public void Stop() { session++; Silence(); Hide(); }

        /// <summary>For screenshots.</summary>
        internal void Pretend(string what, string word) { all = what; Highlight(what.IndexOf(word, StringComparison.Ordinal), word.Length); }
    }
}
