namespace Crawler.Windows;

internal static class Program
{
    const string MutexName = "Crawler.Desktop.SingleInstance";
    const string ShowEventName = "Crawler.Desktop.ShowSettings";

    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // läuft schon: dort das Einstellungsfenster öffnen
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetColorMode(SystemColorMode.System); } catch { }
        Application.ThreadException += (_, e) => Log.Write("ui", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal", e.ExceptionObject as Exception);

        bool trayOnly = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        TrayApp app;
        try
        {
            app = new TrayApp(!trayOnly);
        }
        catch (Exception e)
        {
            Log.Write("start", e);
            MessageBox.Show("Crawler konnte nicht starten:\n\n" + e.Message, "Crawler", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var ctx = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var listener = new Thread(() =>
        {
            while (show.WaitOne())
                ctx.Post(_ => app.ShowSettings(), null);
        }) { IsBackground = true };
        listener.Start();
        Application.Run(app);
    }
}
