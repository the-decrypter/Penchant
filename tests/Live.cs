using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Ui;
using Penchant.Windows;

namespace Penchant.Tests
{
    /// <summary>Tests.exe --live   uses the real mouse, keyboard and clipboard for a few seconds, so don't touch anything meanwhile.</summary>
    static class Live
    {
        static int failures;
        static IntPtr handle;

        static void Check(string what, bool ok) { if (!ok) failures++; Console.WriteLine((ok ? "ok      " : "FAILED  ") + what); }

        static void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
        }

        class NotInFront : Exception { }

        /// <summary>Never send input unless our own window would get it.</summary>
        static void Guard() { if (Native.GetForegroundWindow() != handle) throw new NotInFront(); }

        static void Click(Board board, string key)
        {
            Guard();
            var at = board.Find(key);
            InputSender.Move((int)at.X, (int)at.Y);
            Wait(40);
            InputSender.Button("left", true);
            InputSender.Button("left", false);
            Wait(60);
        }

        public static int Run()
        {
            try { return Steps(); }
            catch (NotInFront) { Console.WriteLine("Stopped: another window is in front, and the test won't type into it."); return 1; }
        }

        static int Steps()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Load(app.Resources);
            Reader.Silent = true;
            var host = new Host("", true);
            var box = new TextBox { FontSize = 20 };
            var window = new Window { Title = "Penchant live test", Width = 500, Height = 160, Content = box, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            window.Show();
            window.Activate();
            handle = new WindowInteropHelper(window).Handle;
            Wait(300);
            if (Native.GetForegroundWindow() != handle)
            {
                // Windows only hands over the front to a window that was clicked. It's on top, so this lands on its own text box.
                var middle = box.PointToScreen(new Point(box.ActualWidth / 2, box.ActualHeight / 2));
                InputSender.Move((int)middle.X, (int)middle.Y);
                InputSender.Button("left", true);
                InputSender.Button("left", false);
                Wait(300);
            }
            Guard();
            box.Focus();

            var board = new Board(host);
            board.Open();
            Wait(300);
            Check("opening the keyboard leaves focus alone", box.IsKeyboardFocused);
            foreach (string key in new[] { "shift", "h", "i", ".", " ", "o", "k", "erase", "n" }) Click(board, key);
            Check("typing arrives, with capitals: \"" + box.Text + "\"", box.Text == "Hi. On");
            Click(board, "Ctrl");
            Click(board, "a");
            Check("Ctrl+A selects", box.SelectedText == box.Text && box.Text.Length > 0);
            Click(board, "Ctrl");
            Click(board, "x");
            Check("Ctrl+X cuts", box.Text == "");
            Check("focus never moved", box.IsKeyboardFocused);
            board.Dismiss();

            box.Text = "Read this out loud please.";
            box.SelectAll();
            string mine = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            Clipboard.SetText("kept");
            Wait(200);
            Guard();
            host.ReadAloud();
            for (int i = 0; i < 20 && !host.IsReading; i++) Wait(100);
            Check("the selection is read", host.IsReading);
            Wait(300);
            Check("the clipboard is put back", Clipboard.GetText() == "kept");
            host.ReadAloud();
            Check("asking again stops it", !host.IsReading);
            if (mine != null) Clipboard.SetText(mine);
            window.Close();
            return failures;
        }
    }
}
