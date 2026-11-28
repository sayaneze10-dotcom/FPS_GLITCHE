using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace FpsGlitche
{
    public partial class App : Application
    {
        private Mutex _mutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, "FPSGlitche_SingleInstance_its_simo_pero", out bool first);
            if (!first)
            {
                MessageBox.Show("FPS GLITCHE is already running (check the system tray).", "FPS GLITCHE");
                Shutdown();
                return;
            }
            DispatcherUnhandledException += (s, ex) =>
            {
                try { File.AppendAllText(Path.Combine(Store.Dir, "error.log"), DateTime.Now + "\n" + ex.Exception + "\n\n"); } catch { }
                MessageBox.Show("Unexpected error: " + ex.Exception.Message + "\nDetails saved in error.log", "FPS GLITCHE");
                ex.Handled = true;
            };
            base.OnStartup(e);
        }
    }
}
