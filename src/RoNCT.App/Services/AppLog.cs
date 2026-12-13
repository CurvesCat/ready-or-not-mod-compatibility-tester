namespace RoNCT.App.Services;

/// <summary>
/// Append-only debug log shared by UI and background threads. Logging never
/// throws: a disk problem must not break the flow being logged.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();

    public static string LogFile =>
        Path.Combine(AppSettings.DataDirectory, "logs", "debug.log");

    /// <summary>General progress line.</summary>
    public static void Log(string message)
        => Write("INFO", message);

    /// <summary>User-initiated action; greppable audit trail for support.</summary>
    public static void UserAction(string action)
        => Write("USER_ACTION", action);

    /// <summary>Failure worth inspecting even when handled.</summary>
    public static void Error(string message)
        => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
                File.AppendAllText(LogFile, line);
            }
        }
        catch
        {
            // Never let logging break the app.
        }
    }
}
