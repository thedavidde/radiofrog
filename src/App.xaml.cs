using System;
using System.IO;
using System.Windows;

namespace Radiofrog
{
    public partial class App : Application
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            Core.L.Bootstrap();
            DispatcherUnhandledException += (s, a) =>
            {
                a.Handled = true; // Sendung läuft weiter – Fehler nur melden
                LogCrash(a.Exception);
                MessageBox.Show(a.Exception.Message, global::Radiofrog.Core.L.T("Radiofrog – Fehler"), MessageBoxButton.OK, MessageBoxImage.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, a) => LogCrash(a.ExceptionObject as Exception);
            // Lange Garbage-Collection-Pausen vermeiden (würden den Audio-Thread anhalten)
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            // Prüfhilfe für Tests unter Wine (dort stürzt der Grafiktreiber bei Tooltip-Fenstern ab)
            if (Environment.GetEnvironmentVariable("RADIOFROG_TEST_NOTOOLTIP") == "1")
                EventManager.RegisterClassHandler(typeof(FrameworkElement), System.Windows.Controls.ToolTipService.ToolTipOpeningEvent, new System.Windows.Controls.ToolTipEventHandler((o, a) => a.Handled = true));
            base.OnStartup(e);
            var progress=new Ui.StartupProgress(); progress.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            Ui.StartupProgress.Report(global::Radiofrog.Core.L.T("Einstellungen und Geräte werden vorbereitet …"));
            var window = new MainWindow(); MainWindow = window;
            progress.Close();
            StartupTrace.Mark(global::Radiofrog.Core.L.T("Hauptfenster wird angezeigt"));
            ShutdownMode = ShutdownMode.OnMainWindowClose; window.Show();
        }

        public static void LogCrash(Exception ex)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "fehler.log"), DateTime.Now.ToString("s") + "  " + ex + "\r\n\r\n");
            }
            catch { }
        }
    }
}
