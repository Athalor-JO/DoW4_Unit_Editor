using DoW4UnitEditor.UI;

namespace DoW4UnitEditor;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception);
        Application.Run(new MainForm());
    }

    /// <summary>Writes crash_log.txt next to the exe and tells the user where it is.</summary>
    static void Report(Exception ex)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "crash_log.txt");
        try
        {
            File.AppendAllText(path, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  v{typeof(Program).Assembly.GetName().Version}\r\n{ex}\r\n\r\n");
        }
        catch { path = null; }
        MessageBox.Show((ex?.Message ?? "Unknown error") + "\n\n" +
            (path != null ? "Details were saved to:\n" + path : ex?.ToString()) +
            "\n\nIf the game behaves oddly: Game → Restore originals.",
            "Unexpected error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
