using FolderLeap.Core;

namespace FolderLeap.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderLeap");
        Directory.CreateDirectory(dataDirectory);
        var log = new FileLog(Path.Combine(dataDirectory, "log.txt"));

        // Errors in the user interface are logged (type and call stack only, never names) and do not close the program.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => log.Write("ui error " + e.Exception.GetType().Name + Environment.NewLine + e.Exception.StackTrace);

        using var mutex = new Mutex(true, @"Local\FolderLeap.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            UiText.SetLanguage("auto");
            MessageBox.Show(UiText.Get("Error.AlreadyRunning"), UiText.Get("App.Name"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var app = new TrayApp(dataDirectory, log);
        Application.Run(app);
        GC.KeepAlive(mutex);
    }
}
