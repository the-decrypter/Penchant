using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using Penchant.Ui;

[assembly: AssemblyTitle("Penchant")]
[assembly: AssemblyProduct("Penchant")]
[assembly: AssemblyCompany("Penchant contributors")]
[assembly: AssemblyCopyright("Penchant contributors, GPL-3.0")]
[assembly: AssemblyDescription("Makes a drawing tablet work like a good mouse")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Penchant
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--trainer") return Train(args);

            // The installer uses --quit to close a running copy, and --setup to open the tutorial.
            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Penchant.Show"))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Penchant.Quit"))
            using (var running = new Mutex(true, "Penchant.Running", out first))
            {
                if (args.Contains("--quit")) { if (!first) quit.Set(); return 0; }
                if (!first)
                {
                    Penchant.Windows.Native.AllowSetForegroundWindow(-1);   // let the running copy bring its panel forward
                    show.Set();
                    return 0;
                }
                quit.Reset();

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // Windows this small don't need the graphics card, and it saves a lot of memory.
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                Theme.Load(app.Resources);
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Penchant");
                app.DispatcherUnhandledException += (s, e) => Log(folder, e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(folder, e.ExceptionObject);

                var host = new Host(folder, false);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke((Action)host.ShowPanel); }, null, -1, false);
                ThreadPool.RegisterWaitForSingleObject(quit, delegate { app.Dispatcher.BeginInvoke((Action)host.Quit); }, null, -1, false);
                if (args.Contains("--setup") || host.Engine.Settings.LastSeenVersion == "") host.ShowTutorial();
                else if (!args.Contains("--background")) host.ShowPanel();
                app.Run();
                return 0;
            }
        }

        /// <summary>The aim trainer. It gets the graphics card, which the rest of the app leaves alone.</summary>
        static int Train(string[] args)
        {
            double degrees;
            if (!double.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out degrees) || degrees <= 0) return 0;
            var app = new Application();
            Theme.Load(app.Resources);
            var trainer = new Trainer(degrees, args.Contains("--find"));
            app.Run(trainer);
            return (int)(trainer.BestGain * 1000);
        }

        static void Log(string folder, object error)
        {
            try { File.AppendAllText(Path.Combine(folder, "errors.log"), DateTime.Now.ToString("s") + " " + error + Environment.NewLine); }
            catch (IOException) { }
        }
    }
}
