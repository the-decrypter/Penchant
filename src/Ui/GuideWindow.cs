using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Windows;

namespace Penchant.Ui
{
    /// <summary>An ordinary window that watches the pen. Shared by the tutorial and the tablet check.</summary>
    abstract class GuideWindow : Window
    {
        protected readonly Host Host;
        readonly List<Sample> samples = new List<Sample>();
        readonly List<KeyValuePair<int, bool>> presses = new List<KeyValuePair<int, bool>>();
        readonly List<int> picks = new List<int>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };

        protected GuideWindow(Host host, string title, double width, double height)
        {
            Host = host;
            Title = title;
            Width = width;
            Height = height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontSize = 14;
            Icon = Host.WindowIcon();
            SetResourceReference(BackgroundProperty, "Back");
            SetResourceReference(FontFamilyProperty, "Text");

            Action<Sample> onSample = s => { lock (samples) samples.Add(s); };
            Action<int, bool> onInput = (i, down) => { lock (presses) presses.Add(new KeyValuePair<int, bool>(i, down)); };
            Action<int> onPick = i => { lock (picks) picks.Add(i); };
            host.Engine.ReleaseAll();
            host.Engine.ListenOnly = true;
            host.Engine.Sampled += onSample;
            host.Engine.InputChanged += onInput;
            host.Engine.MenuPicked += onPick;
            timer.Tick += delegate { Pump(); };
            timer.Start();
            Closed += delegate
            {
                timer.Stop();
                host.Engine.Sampled -= onSample;
                host.Engine.InputChanged -= onInput;
                host.Engine.MenuPicked -= onPick;
                host.Engine.ReleaseAll();
                host.Engine.ListenOnly = host.Engine.PracticeMenu = host.Engine.MuteTip = false;
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Native.SetDark(new WindowInteropHelper(this).Handle, Theme.Dark);
        }

        void Pump()
        {
            Sample[] s; KeyValuePair<int, bool>[] p; int[] m;
            lock (samples) { s = samples.ToArray(); samples.Clear(); }
            lock (presses) { p = presses.ToArray(); presses.Clear(); }
            lock (picks) { m = picks.ToArray(); picks.Clear(); }
            foreach (var x in s) OnSample(x);
            foreach (var x in p) OnInput(x.Key, x.Value);
            foreach (var x in m) OnPick(x);
            OnFrame();
        }

        protected virtual void OnSample(Sample s) { }
        protected virtual void OnInput(int input, bool down) { }
        protected virtual void OnPick(int choice) { }
        protected virtual void OnFrame() { }
    }
}
