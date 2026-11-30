using System.Text;

namespace DevLiteServer.Core;

public static class AppLogger
{
    private const long MaxLogSizeBytes = 2 * 1024 * 1024;
    private static readonly object SyncLock = new();
    private static string? _appRoot;

    /// <summary>
    /// Initializes the logger with the resolved application root directory.
    /// </summary>
    public static void Initialize(string appRoot)
    {
        if (!string.IsNullOrWhiteSpace(appRoot))
        {
            _appRoot = appRoot;
        }
    }

    public static string GetLogFilePath()
    {
        string root = _appRoot ?? AppPaths.ResolveRoot();
        return Path.Combine(root, "logs", "devlite.log");
    }

    public static void Info(string source, string message) => Write("INFO", source, message);

    public static void Warn(string source, string message) => Write("WARN", source, message);

    public static void Error(string source, string message, Exception? ex = null) => Write("ERROR", source, message, ex);

    private static void Write(string level, string source, string message, Exception? ex = null)
    {
        try
        {
            string logPath = GetLogFilePath();
            string? logsDir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(logsDir) && !Directory.Exists(logsDir))
            {
                Directory.CreateDirectory(logsDir);
            }

            var sb = new StringBuilder();
            sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] ")
              .Append('[').Append(level).Append("] ")
              .Append('[').Append(string.IsNullOrWhiteSpace(source) ? "App" : source).Append("] ")
              .AppendLine(message);

            if (ex != null)
            {
                sb.AppendLine($"Exception: {ex.GetType().FullName}: {ex.Message}");
                if (!string.IsNullOrEmpty(ex.StackTrace))
                {
                    sb.AppendLine(ex.StackTrace);
                }
            }

            lock (SyncLock)
            {
                if (File.Exists(logPath))
                {
                    var info = new FileInfo(logPath);
                    if (info.Length >= MaxLogSizeBytes)
                    {
                        string prevPath = Path.Combine(logsDir ?? string.Empty, "devlite.prev.log");
                        File.Move(logPath, prevPath, overwrite: true);
                    }
                }

                File.AppendAllText(logPath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never throw or block execution/shutdown
        }
    }
}
