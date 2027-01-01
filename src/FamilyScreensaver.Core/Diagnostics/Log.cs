using System.Globalization;
using System.Text;

namespace FamilyScreensaver.Core.Diagnostics;

/// <summary>
/// Minimal thread-safe append-only file log with size-based rotation. Logging must never throw: a
/// crashing screensaver is worse than a missing log line.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();

    /// <summary>Absolute path of the log file; when null, logging is a no-op.</summary>
    public static string? FilePath { get; set; }

    /// <summary>When the log exceeds this size, it is moved to <c>.old</c> (replacing any previous copy).</summary>
    public static long MaxFileBytes { get; set; } = 5 * 1024 * 1024;

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    /// <summary>The end of the log (at most <paramref name="maxChars"/> characters); empty if none.</summary>
    public static string ReadTail(int maxChars = 200_000)
    {
        string? path = FilePath;
        if (path is null || maxChars <= 0)
            return string.Empty;

        try
        {
            lock (Gate)
            {
                if (!File.Exists(path))
                    return string.Empty;

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long length = stream.Length;
                if (length == 0)
                    return string.Empty;

                // Read at most 4 bytes per char (max UTF-8 width) plus a tiny margin, instead of loading the whole file.
                long maxBytes = Math.Min(length, (long)maxChars * 4 + 4);
                long offset = length - maxBytes;
                stream.Seek(offset, SeekOrigin.Begin);

                var buffer = new byte[maxBytes];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n == 0)
                        break;
                    read += n;
                }

                int start = 0;
                // Skip UTF-8 continuation bytes when starting mid-file so the first character isn't garbled.
                if (offset > 0)
                {
                    while (start < read && (buffer[start] & 0b1100_0000) == 0b1000_0000)
                        start++;
                }

                string text = Encoding.UTF8.GetString(buffer, start, read - start);
                return text.Length <= maxChars ? text : text[^maxChars..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"(Could not read the log: {ex.Message})";
        }
    }

    /// <summary>Empties the log file (and removes any rotated backup). Returns false if it could not be cleared.</summary>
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
                string backup = BackupPath(path);
                if (File.Exists(backup))
                    File.Delete(backup);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string BackupPath(string path) => path + ".old";

    private static void RotateIfNeeded(string path)
    {
        long max = MaxFileBytes;
        if (max <= 0 || !File.Exists(path))
            return;
        if (new FileInfo(path).Length >= max)
            File.Move(path, BackupPath(path), overwrite: true);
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
                RotateIfNeeded(path);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Swallow: nowhere else to report it.
        }
    }
}
