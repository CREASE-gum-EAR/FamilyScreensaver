using System.Globalization;

namespace FamilyScreensaver.Core.Diagnostics;

/// <summary>
/// Minimal thread-safe append-only file log. Logging must never throw: a crashing screensaver is
/// worse than a missing log line.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();

    /// <summary>Absolute path of the log file; when null, logging is a no-op.</summary>
    public static string? FilePath { get; set; }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    /// <summary>The end of the log (at most <paramref name="maxChars"/> characters); empty if none.</summary>
    public static string ReadTail(int maxChars = 200_000)
    {
        string? path = FilePath;
        if (path is null)
            return string.Empty;

        try
        {
            lock (Gate)
            {
                if (!File.Exists(path))
                    return string.Empty;
                string text = File.ReadAllText(path);
                return text.Length <= maxChars ? text : text[^maxChars..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"(Could not read the log: {ex.Message})";
        }
    }

    /// <summary>Empties the log file. Returns false if it could not be cleared.</summary>
    public static bool Clear()
    {
        string? path = FilePath;
        if (path is null)
            return true;

        try
        {
            lock (Gate)
            {
                if (File.Exists(path))
                    File.WriteAllText(path, string.Empty);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Write(string level, string message, Exception? exception)
    {
        string? path = FilePath;
        if (path is null)
            return;

        string line = string.Create(CultureInfo.InvariantCulture,
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
        if (exception is not null)
            line += Environment.NewLine + exception;

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Swallow: nowhere else to report it.
        }
    }
}
