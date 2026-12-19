using System.Globalization;

namespace FamilyScreensaver.Core;

public enum LaunchMode
{
    /// <summary><c>/s</c> — full-screen on every monitor.</summary>
    Screensaver,

    /// <summary><c>/p &lt;hwnd&gt;</c> — live preview inside the Control Panel window.</summary>
    Preview,

    /// <summary><c>/c</c>, <c>/c:&lt;hwnd&gt;</c> or no arguments — settings dialog.</summary>
    Config,
}

/// <param name="Mode">What Windows asked the screensaver to do.</param>
/// <param name="WindowHandle">Parent (for /p) or owner (for /c) window handle; 0 when none was given.</param>
public readonly record struct LaunchArgs(LaunchMode Mode, nint WindowHandle)
{
    public bool HasWindowHandle => WindowHandle != 0;
}

/// <summary>
/// Parses the arguments Windows passes to a .scr. Flags are case-insensitive, may start with
/// '/' or '-', and the handle may follow as ":1234", " 1234" (same argument) or a separate argument.
/// </summary>
public static class LaunchArgsParser
{
    public static LaunchArgs Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 0)
            return new LaunchArgs(LaunchMode.Config, 0);

        string first = args[0].Trim();
        if (first.Length < 2 || (first[0] != '/' && first[0] != '-'))
            return new LaunchArgs(LaunchMode.Config, 0);

        LaunchMode mode = char.ToLowerInvariant(first[1]) switch
        {
            's' => LaunchMode.Screensaver,
            'p' => LaunchMode.Preview,
            _ => LaunchMode.Config,
        };

        if (mode == LaunchMode.Screensaver)
            return new LaunchArgs(mode, 0);

        string handleText = first[2..].TrimStart(':', ' ').Trim();
        if (handleText.Length == 0 && args.Count > 1)
            handleText = args[1].Trim();

        return new LaunchArgs(mode, ParseHandle(handleText));
    }

    private static nint ParseHandle(string text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? (nint)value : 0;
}
