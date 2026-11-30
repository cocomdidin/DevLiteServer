using System.Runtime.InteropServices;
using DevLiteServer.Core;

namespace DevLiteServer;

static class Program
{
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOGPFAULTERRORBOX = 0x0002;
    private const uint SEM_NOOPENFILEERRORBOX = 0x8000;

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint uMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessShutdownParameters(uint dwLevel, uint dwFlags);

    [STAThread]
    static void Main(string[] args)
    {
        if (!SingleInstance.TryAcquire(out var mutex))
        {
            // Another instance is already running (e.g. in tray).
            // Signal it to restore to foreground and exit this instance immediately.
            SingleInstance.SignalFirstInstance();
            return;
        }

        try
        {
            // Suppress Windows critical/crash error popups for this process and all child processes
            SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
            // Request Windows to notify DevLiteServer first before tearing down child console/daemon processes
            SetProcessShutdownParameters(0x3FF, 0);
        }
        catch
        {
            // Best-effort OS process flags
        }

        string appRoot = AppPaths.ResolveRoot();
        AppLogger.Initialize(appRoot);
        AppLogger.Info("App", $"Starting DevLiteServer (PID={Environment.ProcessId}, Root={appRoot}).");

        // Clean up legacy multi-file artifacts left by pre-single-file releases
        AppPaths.CleanupLegacyArtifacts();

        bool startMinimized = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
                                            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                                            a.Equals("-tray", StringComparison.OrdinalIgnoreCase));

        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
                AppLogger.Error("UI", "Unhandled UI thread exception.", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                AppLogger.Error("AppDomain", $"Unhandled domain exception (IsTerminating={e.IsTerminating}).", e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                AppLogger.Error("TaskScheduler", "Unobserved task exception.", e.Exception);
                e.SetObserved();
            };

            ApplicationConfiguration.Initialize();
            Application.SetColorMode(SystemColorMode.System);
            Application.Run(new MainForm(startMinimized));
        }
        catch (Exception ex)
        {
            AppLogger.Error("App", "Fatal unhandled exception in Main.", ex);
            throw;
        }
        finally
        {
            mutex?.ReleaseMutex();
            mutex?.Dispose();
        }
    }
}
