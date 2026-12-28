using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Penchant.Core;
using Penchant.Ui;

namespace Penchant.Tests
{
    /// <summary>Tests.exe --penload   how much processor time the live view of the pen takes, resting and drawing.</summary>
    static class PenLoad
    {
        public static int Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Load(app.Resources);
            var host = new Host("", true);
            var window = new Panel(host) { Title = "Penchant load test", ShowActivated = false };
            var view = window.Live;
            window.Show();
            Wait(1.5);
            double idle = Measure(3);
            bool stop = false;
            var pen = new Thread(() =>
            {
                double sent = host.Now;
                while (!stop)
                {
                    for (; sent < host.Now; sent += 0.004)
                        view.Feed(new Sample { Time = sent, X = 50 + 40 * Math.Sin(sent * 5), Y = 38 + 30 * Math.Cos(sent * 7), Pressure = 40, RawPressure = 3000 });
                    Thread.Sleep(4);
                }
            }) { IsBackground = true };
            pen.Start();
            Wait(1);
            double drawing = Measure(4);
            // Screen readers, and many other programs, look inside windows. That makes every layout pass dearer.
            var look = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes; $e=[Windows.Automation.AutomationElement]; $w=$e::RootElement.FindFirst('Children',(New-Object Windows.Automation.PropertyCondition $e::NameProperty,'Penchant load test')); 1..12 | % { $w.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition).Count | Out-Null; Start-Sleep -Milliseconds 400 }\"") { UseShellExecute = false, CreateNoWindow = true });
            Wait(2.5);
            double watched = Measure(4);
            look.WaitForExit(8000);
            double seen = Measure(3);
            stop = true;
            Wait(1.5);
            double after = Measure(2);
            window.Close();
            Wait(0.3);
            double closed = Measure(2);
            Console.WriteLine("resting {0:0.0}%  drawing {1:0.0}%  after {2:0.0}%  closed {3:0.0}%  drawing while inspected {4:0.0}%  drawing since {5:0.0}% of one core", idle, drawing, after, closed, watched, seen);
            return idle < 3 && drawing < 25 && seen < 25 && after < 3 && closed < 3 ? 0 : 1;
        }

        static double Measure(double seconds)
        {
            var clock = Stopwatch.StartNew();
            var before = Process.GetCurrentProcess().TotalProcessorTime;
            Wait(seconds);
            return (Process.GetCurrentProcess().TotalProcessorTime - before).TotalSeconds / clock.Elapsed.TotalSeconds * 100;
        }

        static void Wait(double seconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
