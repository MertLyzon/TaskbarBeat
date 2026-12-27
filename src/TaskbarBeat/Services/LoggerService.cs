using System.IO;
using System.Text;

namespace TaskbarBeat.Services;

public static class LoggerService
{
    private const long MaxLogBytes = 1024 * 1024; // 1 MB
    private static readonly object SyncRoot = new();
    private static readonly string LogsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TaskbarBeat",
        "logs");
    private static readonly string LogFilePath = Path.Combine(LogsDir, "app.log");

    public static string GetLogsDirectory()
    {
        try
        {
            Directory.CreateDirectory(LogsDir);
        }
        catch
        {
            // Ignore IO errors when creating log directory
        }

        return LogsDir;
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (SyncRoot)
            {
                Directory.CreateDirectory(LogsDir);

                if (File.Exists(LogFilePath))
                {
                    var info = new FileInfo(LogFilePath);
                    if (info.Length > MaxLogBytes)
                    {
                        string backup = LogFilePath + ".old";
                        File.Move(LogFilePath, backup, overwrite: true);
                    }
                }

                var sb = new StringBuilder();
                sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                  .Append(" [").Append(level).Append("] ")
                  .AppendLine(message);

                if (ex is not null)
                {
                    sb.AppendLine(ex.ToString());
                }

                File.AppendAllText(LogFilePath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Never throw from the logger
        }
    }
}
