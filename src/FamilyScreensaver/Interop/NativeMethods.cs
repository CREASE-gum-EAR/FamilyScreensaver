using System.Runtime.InteropServices;

namespace FamilyScreensaver.Interop;

internal static class NativeMethods
{
    public const int WS_CHILD = 0x40000000;
    public const int WS_VISIBLE = 0x10000000;
    public const int WS_CLIPCHILDREN = 0x02000000;

    public const uint MONITORINFOF_PRIMARY = 0x1;

    public const uint SWP_NOACTIVATE = 0x0010;
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    public const uint ES_CONTINUOUS = 0x80000000;
    public const uint ES_SYSTEM_REQUIRED = 0x00000001;
    public const uint ES_DISPLAY_REQUIRED = 0x00000002;

    /// <summary>Keeps the display/system awake (per thread; cleared by passing ES_CONTINUOUS alone).</summary>
    [DllImport("kernel32.dll")]
    public static extern uint SetThreadExecutionState(uint esFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    /// <summary>Attaches a named value to a window (of any process); it disappears with the window.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetProp(IntPtr hWnd, string name, IntPtr value);

    /// <summary>The value attached with <see cref="SetProp"/>, or 0 if there is none.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr GetProp(IntPtr hWnd, string name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existingFileName, string? newFileName, int flags);

    /// <summary>Deletes a file or empty folder at the next restart (needs administrator rights).</summary>
    public static bool DeleteAtRestart(string path) => MoveFileEx(path, null, MOVEFILE_DELAY_UNTIL_REBOOT);

    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Turns the monitors off until the next input. Only ever send this to one window of our own:
    /// broadcasting it makes the monitors flicker.
    /// </summary>
    public static bool TurnDisplayOff(IntPtr ownWindow) =>
        PostMessage(ownWindow, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));

    private const int SystemExecutionState = 16;

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out uint output, uint outputLength);

    /// <summary>Whether any program is asking Windows to keep the display on. True if unknown, to be safe.</summary>
    public static bool IsDisplayRequested() =>
        CallNtPowerInformation(SystemExecutionState, IntPtr.Zero, 0, out uint state, sizeof(uint)) != 0
        || (state & ES_DISPLAY_REQUIRED) != 0;

    public const int WM_POWERBROADCAST = 0x0218;
    public const int PBT_POWERSETTINGCHANGE = 0x8013;

    /// <summary>Sent with 0 = display off, 1 = on, 2 = dimmed (all monitors of the console session).</summary>
    public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    /// <summary>
    /// The setting and value in a WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE message's lParam
    /// (POWERBROADCAST_SETTING: a GUID, a DWORD length, then the data).
    /// </summary>
    public static (Guid Setting, int Value) ReadPowerSetting(IntPtr lParam)
    {
        Guid setting = Marshal.PtrToStructure<Guid>(lParam);
        int length = Marshal.ReadInt32(lParam, 16);
        int value = length >= 4 ? Marshal.ReadInt32(lParam, 20) : 0;
        return (setting, value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    /// <summary>Time since the last keyboard or mouse input anywhere on the system (Windows' idle clock).</summary>
    public static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
            return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, out uint value);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    private static readonly Guid VideoSubgroup = new("7516b95f-f776-4464-8c53-06167f40cc99");
    private static readonly Guid VideoIdle = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
    private static readonly Guid SleepSubgroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid StandbyIdle = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");

    /// <summary>
    /// The active power plan's "turn off the display after" and "put the computer to sleep after" times
    /// for the current power source (plugged in or on battery). Null where unset ("never") or unreadable.
    /// </summary>
    public static (TimeSpan? DisplayOff, TimeSpan? Sleep) PowerTimeouts()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr schemePtr) != 0)
            return (null, null);
        try
        {
            Guid scheme = Marshal.PtrToStructure<Guid>(schemePtr);
            bool onBattery = GetSystemPowerStatus(out SYSTEM_POWER_STATUS status) && status.ACLineStatus == 0;
            return (Read(scheme, VideoSubgroup, VideoIdle, onBattery), Read(scheme, SleepSubgroup, StandbyIdle, onBattery));
        }
        finally
        {
            LocalFree(schemePtr);
        }
    }

    private static TimeSpan? Read(Guid scheme, Guid subGroup, Guid setting, bool onBattery)
    {
        uint seconds;
        uint result = onBattery
            ? PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out seconds)
            : PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out seconds);
        return result == 0 && seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
    }
}
