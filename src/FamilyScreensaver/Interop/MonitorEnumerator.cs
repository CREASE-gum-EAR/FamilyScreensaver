using System.Windows;

namespace FamilyScreensaver.Interop;

/// <summary>Monitor bounds in physical pixels (virtual-screen coordinates).</summary>
internal readonly record struct PixelRect(int Left, int Top, int Width, int Height);

internal readonly record struct MonitorInfo(string DeviceName, PixelRect Bounds, bool IsPrimary);

internal static class MonitorEnumerator
{
    /// <summary>All monitors, primary first. Never empty.</summary>
    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var monitors = new List<MonitorInfo>();

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
            {
                var info = new NativeMethods.MONITORINFOEX
                {
                    cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFOEX>(),
                    szDevice = string.Empty,
                };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref info))
                {
                    NativeMethods.RECT r = info.rcMonitor;
                    monitors.Add(new MonitorInfo(
                        info.szDevice,
                        new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
                        (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0));
                }
                return true;
            },
            IntPtr.Zero);

        if (monitors.Count == 0)
        {
            monitors.Add(new MonitorInfo("primary",
                new PixelRect(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight),
                IsPrimary: true));
        }

        return monitors.OrderByDescending(m => m.IsPrimary).ToList();
    }
}
