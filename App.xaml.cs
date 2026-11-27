using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace GlassIsland
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            try { File.AppendAllText("e:\\GlassIsland\\app.log", $"[{DateTime.Now}] OnStartup\n"); } catch { }

            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
            {
                try { File.AppendAllText("e:\\GlassIsland\\crash.log", $"[{DateTime.Now}] Unhandled: {ev.ExceptionObject}\n"); } catch { }
            };

            DispatcherUnhandledException += (s, ev) =>
            {
                try { File.AppendAllText("e:\\GlassIsland\\crash.log", $"[{DateTime.Now}] Dispatcher: {ev.Exception}\n"); } catch { }
                ev.Handled = true;
            };

            AppDomain.CurrentDomain.ProcessExit += (s, ev) =>
            {
                try { File.AppendAllText("e:\\GlassIsland\\app.log", $"[{DateTime.Now}] ProcessExit\n{new System.Diagnostics.StackTrace()}\n"); } catch { }
            };

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { File.AppendAllText("e:\\GlassIsland\\app.log", $"[{DateTime.Now}] OnExit (ExitCode={e.ApplicationExitCode})\n{new System.Diagnostics.StackTrace()}\n"); } catch { }
            base.OnExit(e);
        }
    }
}
