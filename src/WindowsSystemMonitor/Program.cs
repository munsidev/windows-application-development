using WindowsSystemMonitor.UI;

namespace WindowsSystemMonitor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Ensure unexpected UI or background exceptions fail gracefully rather than silently crashing.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, args) =>
        {
            MessageBox.Show(
                $"An unexpected UI error occurred:\n\n{args.Exception.Message}\n\nThe monitor will attempt to continue running.",
                "Unexpected Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        };

        Application.Run(new MainForm());
    }
}
