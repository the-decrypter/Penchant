using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>Turns pen strokes into typed words, and shows what it is doing above the taskbar.</summary>
    class Scribe
    {
        readonly Host host;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        readonly Handwriting reader = new Handwriting();
        WritePopup popup;
        Thread thread;
        int newest;
        readonly Stack<int> typed = new Stack<int>();       // how long the last words were
        double typedAt = -100;
        IntPtr typedInto, startedIn;

        public Scribe(Host host)
        {
            this.host = host;
            host.Engine.Inked += (step, word, ink) => ui.BeginInvoke((Action)(() => Handle(step, word, ink)));
            // A click may have put the caret somewhere else, where no space is wanted.
            host.Engine.InputChanged += (input, down) => { if (down && input != Inputs.Tip) ui.BeginInvoke((Action)(() => { typedAt = -100; typed.Clear(); })); };
        }

        WritePopup Popup { get { return popup ?? (popup = new WritePopup(host)); } }

        void Handle(InkStep step, int word, List<List<InkPoint>> ink)
        {
            int number = ++newest;
            switch (step)
            {
                case InkStep.Maybe:
                    Do(() =>
                    {
                        if (number != Volatile.Read(ref newest)) return;    // another stroke came in meanwhile, and will be looked at
                        var window = Native.GetForegroundWindow();
                        var r = reader.Read(ink);
                        if (!Handwriting.Convincing(r, reader.Words) || !TextBoxes.Focused() || !host.Engine.TakeInk(word)) return;
                        ui.BeginInvoke((Action)(() => { startedIn = window; Popup.Writing(r.Text); }));
                    });
                    break;
                case InkStep.On:
                    startedIn = IntPtr.Zero;
                    Popup.Writing("");
                    Do(() => { if (!reader.Available) ui.BeginInvoke((Action)(() => { host.Engine.StopWriting(); Popup.Finish("\uE783", "Windows has no handwriting for your language. You can add it in Windows' language settings.", 5); })); });
                    break;
                case InkStep.Changed:
                    Do(() =>
                    {
                        if (number != Volatile.Read(ref newest)) return;
                        string text = reader.Read(ink).Text;
                        ui.BeginInvoke((Action)(() => { if (number == newest) Popup.Writing(text); }));
                    });
                    break;
                case InkStep.Done:
                    Do(() => { string text = reader.Read(ink).Text; ui.BeginInvoke((Action)(() => Type(text, ink))); });
                    break;
                case InkStep.Erase: Erase(); break;
                case InkStep.Stopped: if (popup != null) Popup.Finish("\uE711", "Not typed", 0.9); break;
                case InkStep.Off: if (popup != null) Popup.Finish("\uE73E", "Writing off", 0.9); break;
            }
        }

        void Type(string text, List<List<InkPoint>> ink)
        {
            bool on = host.Engine.WriteMode;
            var window = Native.GetForegroundWindow();
            if (text == "") { Popup.Typed("", "Couldn't read that", ink, on); return; }
            if (!on && window != startedIn) { Popup.Typed(text, "Not typed: another window opened", ink, false); return; }
            // Words written one after another want a space between them.
            bool follows = window == typedInto && host.Now - typedAt < 20 && ".,!?;:')".IndexOf(text[0]) < 0;
            if (window != typedInto || !follows && host.Now - typedAt > 20) typed.Clear();
            string all = (follows ? " " : "") + text;
            InputSender.Text(all);
            typed.Push(all.Length);
            typedInto = window;
            typedAt = host.Now;
            Popup.Typed(text, "Typed", ink, on);
            host.Engine.AllowErase(host.Now);
        }

        /// <summary>Takes back the last word, and then the one before.</summary>
        void Erase()
        {
            if (typed.Count > 0 && Native.GetForegroundWindow() == typedInto)
            {
                for (int i = typed.Pop(); i > 0; i--) { InputSender.Keys("Backspace", true); InputSender.Keys("Backspace", false); }
                Popup.Deleted(host.Engine.WriteMode);
            }
            else Popup.Finish("\uE783", "Nothing left to delete", 1.6);
            typedAt = typed.Count > 0 ? host.Now : -100;
            if (typed.Count > 0) host.Engine.AllowErase(host.Now);
        }

        void Do(Action action)
        {
            if (thread == null)
            {
                thread = new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "Handwriting" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            work.Add(action);
        }
    }

    /// <summary>Where the connection notices appear: the pen's strokes as they are drawn, and the word they make.</summary>
    class WritePopup : Overlay
    {
        readonly Host host;
        readonly WordView view = new WordView { Width = 300, Height = 84 };
        readonly TextBlock word = Kit.Text("", 20, "Fg", true), note = Kit.Text("", 12, "FgDim"), icon = Kit.Icon("\uE70F", 14);
        readonly DispatcherTimer drawing = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) }, leaving = new DispatcherTimer();
        bool waiting;

        public WritePopup(Host host)
        {
            this.host = host;
            Width = 340; Height = 176;
            Opacity = 0;
            word.TextWrapping = TextWrapping.NoWrap;
            word.TextTrimming = TextTrimming.CharacterEllipsis;
            word.HorizontalAlignment = HorizontalAlignment.Center;
            var paper = new Border { CornerRadius = new CornerRadius(6), Child = view };
            paper.SetResourceReference(Border.BackgroundProperty, "Control");
            icon.Margin = new Thickness(0, 0, 8, 0);
            var small = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            small.Children.Add(icon);
            small.Children.Add(note);
            word.Margin = new Thickness(0, 6, 0, 2);
            var card = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(18, 14, 18, 10), Child = Kit.Stack(paper, word, small) };
            card.SetResourceReference(Border.BackgroundProperty, "Menu");
            card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Content = card;
            drawing.Tick += delegate { var ink = host.Engine.CurrentInk(); if (ink != null && ink.Count > 0) { view.Draw(ink); if (waiting) { waiting = false; word.Text = ""; Say("\uE70F", "Rest the pen to type it, press a pen button to cancel"); } } };
            leaving.Tick += delegate { leaving.Stop(); drawing.Stop(); Fade(0, 200, delegate { if (!leaving.IsEnabled && !drawing.IsEnabled) Hide(); }); };
        }

        public void Writing(string text)
        {
            word.Text = text;
            Say("\uE70F", text == "" ? "Write a word on the tablet" : "Rest the pen to type it, press a pen button to cancel");
            if (text == "") { view.Draw(new List<List<InkPoint>>()); waiting = true; }
            leaving.Stop();
            Appear();
            drawing.Start();
        }

        /// <summary>stay: write mode is on, so another word may follow.</summary>
        public void Typed(string text, string how, List<List<InkPoint>> ink, bool stay)
        {
            word.Text = text;
            view.Draw(ink);
            waiting = stay;
            Appear();
            Finish(how == "Typed" ? "\uE73E" : "\uE783", how == "Typed" ? "Typed. Press the click button twice to delete it" : how, how == "Typed" ? 2.5 : 1.6);
            if (stay) leaving.Stop();
        }

        public void Deleted(bool stay)
        {
            word.Text = "";
            view.Draw(new List<List<InkPoint>>());
            waiting = stay;
            Finish("\uE74D", "Deleted", 1.4);
            if (stay) leaving.Stop();
        }

        public void Finish(string glyph, string how, double seconds)
        {
            Say(glyph, how);
            Appear();
            if (!waiting) drawing.Stop();
            leaving.Stop();
            leaving.Interval = TimeSpan.FromSeconds(seconds);
            leaving.Start();
        }

        internal void Pretend(string text, List<List<InkPoint>> ink)
        {
            word.Text = text;
            Say("\uE70F", "Rest the pen to type it, press a pen button to cancel");
            view.Draw(ink);
        }

        void Say(string glyph, string how) { icon.Text = glyph; note.Text = how; }

        void Appear()
        {
            var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            double scale = Native.ScaleAt(area.Left + 1, area.Top + 1);
            if (!IsVisible) Show();
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), area.Left + (area.Width - (int)(Width * scale)) / 2, area.Bottom - (int)((Height + 14) * scale), 0, 0, 0x0011);
            Fade(1, 120);
        }
    }
}
