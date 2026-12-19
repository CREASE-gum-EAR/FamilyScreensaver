using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FamilyScreensaver.Interop;

/// <summary>
/// Gets a video's poster frame from Windows' thumbnail system (the same frame Explorer shows), which
/// uses the installed Media Foundation codecs and the thumbnail cache. Offline; no extra packages.
/// </summary>
internal static class ShellThumbnail
{
    private static readonly Guid ImageFactoryId = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    /// <summary>
    /// Returns a frozen frame fitted inside a <paramref name="box"/>×<paramref name="box"/> square.
    /// Throws if Windows can't make a thumbnail (e.g. a missing codec); never returns a generic icon.
    /// </summary>
    public static BitmapSource Get(string path, int box)
    {
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ImageFactoryId, out IShellItemImageFactory factory);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            hr = factory.GetImage(new NativeSize { Width = box, Height = box }, ThumbnailFlags.ThumbnailOnly, out IntPtr bitmap);
            Marshal.ThrowExceptionForHR(hr);
            try
            {
                BitmapSource source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                // Thumbnails can carry an unused alpha channel; drop it, and copy the pixels so nothing
                // refers to the native bitmap after it's deleted.
                var copy = new WriteableBitmap(new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0));
                copy.Freeze();
                return copy;
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    [Flags]
    private enum ThumbnailFlags
    {
        ResizeToFit = 0x0,
        BiggerSizeOk = 0x1,
        MemoryOnly = 0x2,
        IconOnly = 0x4,
        ThumbnailOnly = 0x8,
        InCacheOnly = 0x10,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, ThumbnailFlags flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);
}
