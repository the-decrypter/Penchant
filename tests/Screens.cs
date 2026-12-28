using System;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Ui;

namespace Penchant.Tests
{
    /// <summary>Tests.exe --screens docs\images   draws every page to a PNG, for the README and for checking layouts.</summary>
    static class Screens
    {
        public static void Save(string folder)
        {
            Directory.CreateDirectory(folder);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Load(app.Resources);
            var host = new Host("", true);

            foreach (string page in new[] { "home", "pointer", "buttons", "button", "menu", "keyboard", "experiments", "profiles", "hints", "general" })
            {
                var panel = new Panel(host);
                panel.Show(page);
                if (page == "home") panel.Pretend();
                Draw((FrameworkElement)panel.Content, 380, 620, Path.Combine(folder, "panel-" + page + ".png"));
            }
            for (int i = 0; i < 13; i++)
            {
                var t = new Tutorial(host);
                t.Pretend();
                if (i >= t.Count) { t.Close(); break; }
                t.Show(i);
                Draw((FrameworkElement)t.Content, 684, 521, Path.Combine(folder, "setup-" + i + ".png"));
                t.Close();
            }
            host.Engine.Settings.Current.TapClick = true;
            for (int i = 0; i < 8; i++)
            {
                var g = new GestureSetup(host);
                g.Pretend();
                g.Show(i);
                Draw((FrameworkElement)g.Content, 684, 521, Path.Combine(folder, "gestures-" + i + ".png"));
                g.Close();
            }
            for (int i = 0; i < 6; i++)
            {
                var g = new GameSetup(host);
                g.Pretend();
                g.Show(i);
                Draw((FrameworkElement)g.Content, 684, 521, Path.Combine(folder, "game-" + i + ".png"));
                g.Close();
            }
            host.Engine.Settings.Gestures = true;
            host.Engine.Settings.Fits["VEIKK VK430 V2"] = new GestureFit { Hard = 61 };
            host.SetGameMode(Settings.GameProfile());
            host.Engine.Settings.Active = host.Engine.Settings.Profiles.Count - 1;
            foreach (string page in new[] { "experiments", "game" })
            {
                var panel = new Panel(host);
                panel.Show(page);
                Draw((FrameworkElement)panel.Content, 380, page == "game" ? 900 : 1500, Path.Combine(folder, "panel-" + page + "-on.png"));
            }
            host.SetGameMode(null);
            Draw(new Trainer(0.05, false).Pretend(), 1280, 720, Path.Combine(folder, "trainer.png"));

            Draw(new Trainer(0.05, false).Pretend(Drill.Edit), 1280, 720, Path.Combine(folder, "trainer-edit.png"));

            for (int i = 0; i < 3; i++)
            {
                var e = new EdgeTrainer(host);
                e.Pretend();
                e.Show(i);
                Draw((FrameworkElement)e.Content, 684, 521, Path.Combine(folder, "edges-" + i + ".png"));
                e.Close();
            }
            var writing = new WritePopup(host);
            writing.Pretend("hello there", Hand.Write("hello there"));
            Draw((FrameworkElement)writing.Content, 340, 176, Path.Combine(folder, "writing.png"));

            var checkup = new Checkup(host);
            Draw((FrameworkElement)checkup.Content, 744, 521, Path.Combine(folder, "check.png"));

            var board = new Board(host);
            board.Pretend("hel");
            Draw((FrameworkElement)board.Content, 687, 298, Path.Combine(folder, "keyboard.png"), false);
            var reader = new Reader(host);
            reader.Pretend("Small tablets are lovely to hold. Penchant reads whatever you select, and follows along word by word.", "follows");
            Draw((FrameworkElement)reader.Content, 492, 130, Path.Combine(folder, "reader.png"), false);

            var menu = new MenuOverlay { Left = -4000 };
            menu.Present(400, 400, host.Engine.Settings.Menu, 100, 1);
            Draw((FrameworkElement)menu.Content, 260, 260, Path.Combine(folder, "circle-menu.png"), false);
            menu.Close();
            var edge = new EdgeOverlay();
            edge.Present(400, 400, Edges.Left | Edges.Top, 100);
            Draw((FrameworkElement)edge.Content, 64, 64, Path.Combine(folder, "edge.png"), false);
            edge.Close();
        }

        static void Draw(FrameworkElement content, double width, double height, string path, bool background = true)
        {
            Dispatcher.CurrentDispatcher.Invoke((Action)delegate { }, DispatcherPriority.ApplicationIdle);
            var window = Window.GetWindow(content);
            if (window != null) window.Content = null;
            var holder = new System.Windows.Controls.Border { Child = content, Width = width, Height = height };
            System.Windows.Documents.TextElement.SetFontFamily(holder, (FontFamily)Application.Current.Resources["Text"]);
            System.Windows.Documents.TextElement.SetFontSize(holder, 14);
            if (background) holder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Back");
            holder.Resources = Application.Current.Resources.MergedDictionaries[0];
            using (var source = new HwndSource(new HwndSourceParameters("draw", (int)width, (int)height) { WindowStyle = 0 }) { RootVisual = holder })
            {
                holder.Measure(new Size(width, height));
                holder.Arrange(new Rect(0, 0, width, height));
                Dispatcher.CurrentDispatcher.Invoke((Action)delegate { }, DispatcherPriority.ApplicationIdle);
                var bitmap = new RenderTargetBitmap((int)(width * 2), (int)(height * 2), 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(holder);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(path)) png.Save(file);
            }
        }
    }
}
