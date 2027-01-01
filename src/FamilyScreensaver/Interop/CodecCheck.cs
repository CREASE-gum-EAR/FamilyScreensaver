using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Setup;

namespace FamilyScreensaver.Interop;

/// <summary>
/// Checks, offline, whether Windows can decode HEIC photos and HEVC videos. Must run as the user rather than
/// as administrator, because Microsoft Store extensions are installed per user.
/// </summary>
internal static class CodecCheck
{
    private const string HeifPackage = "Microsoft.HEIFImageExtension_8wekyb3d8bbwe";

    public static IReadOnlyList<CodecExtension> Missing()
    {
        bool heic = CanDecodeHeic(), heif = IsPackageInstalled(HeifPackage), hevc = HasHevcDecoder();
        Log.Info($"Codec check: HEIC photos {(heic ? "work" : "don't work")}, HEIF extension {(heif ? "installed" : "not installed")}, HEVC video decoder {(hevc ? "found" : "not found")}.");
        return CodecPlan.Missing(heic, heif, hevc);
    }

    /// <summary>
    /// Decodes a tiny gray HEIC picture the way photos are decoded. Looking for a HEIF decoder in Windows' list
    /// isn't enough: a picture also needs the HEVC extension.
    /// </summary>
    private static bool CanDecodeHeic()
    {
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(HeicSample));
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            return bitmap.PixelWidth == 64;
        }
        catch (Exception ex)
        {
            Log.Info($"A HEIC test picture couldn't be decoded: {ex.Message}");
            return false;
        }
    }

    private static bool IsPackageInstalled(string familyName)
    {
        uint count = 0, length = 0;
        int result = GetPackagesByPackageFamily(familyName, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
        return result is 0 or ErrorInsufficientBuffer && count > 0;
    }

    private static bool HasHevcDecoder()
    {
        bool started = false;
        try
        {
            if (MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET) != 0)
                return false;
            started = true;

            var inputType = new MFT_REGISTER_TYPE_INFO
            {
                guidMajorType = MFMediaType_Video,
                guidSubtype = MFVideoFormat_HEVC,
            };

            const uint flags = MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_ASYNCMFT | MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_SORTANDFILTER;
            int hr = MFTEnumEx(MFT_CATEGORY_VIDEO_DECODER, flags, ref inputType, IntPtr.Zero, out IntPtr activatePtr, out uint count);
            if (hr != 0 || activatePtr == IntPtr.Zero)
                return false;

            try
            {
                for (int i = 0; i < count; i++)
                {
                    IntPtr unk = Marshal.ReadIntPtr(activatePtr, i * IntPtr.Size);
                    if (unk != IntPtr.Zero)
                        Marshal.Release(unk);
                }
                return count > 0;
            }
            finally
            {
                Marshal.FreeCoTaskMem(activatePtr);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("HEVC codec check failed.", ex);
            return false;
        }
        finally
        {
            if (started)
                MFShutdown();
        }
    }

    // ---------- Media Foundation ----------

    private const uint MF_VERSION = 0x00020070;
    private const uint MFSTARTUP_NOSOCKET = 0x1;
    private const uint MFT_ENUM_FLAG_SYNCMFT = 0x00000001;
    private const uint MFT_ENUM_FLAG_ASYNCMFT = 0x00000002;
    private const uint MFT_ENUM_FLAG_HARDWARE = 0x00000004;
    private const uint MFT_ENUM_FLAG_SORTANDFILTER = 0x00000040;

    private static readonly Guid MFT_CATEGORY_VIDEO_DECODER = new("d6c02d4b-6833-45b4-971a-05a4b04bab91");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_HEVC = new("43564548-0000-0010-8000-00AA00389B71");

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_REGISTER_TYPE_INFO
    {
        public Guid guidMajorType;
        public Guid guidSubtype;
    }

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFTEnumEx(
        Guid guidCategory,
        uint flags,
        ref MFT_REGISTER_TYPE_INFO pInputType,
        IntPtr pOutputType,
        out IntPtr pppMFTActivate,
        out uint pcMFTActivate);

    // ---------- Packages ----------

    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(
        string packageFamilyName, ref uint count, IntPtr packageFullNames, ref uint bufferLength, IntPtr buffer);

    /// <summary>A plain gray 64 x 64 HEIC picture, made for this check.</summary>
    private const string HeicSample =
        "AAAAIGZ0eXBoZWljAAAAAG1pZjFoZWljbWlhZk1pSEIAAAF6bWV0YQAAAAAAAAAhaGRscgAAAAAAAAAAcGljdAAAAAAAAAAAAAAAAAAAAAAOcGl0bQAAAAAAAQAAADhpaW5mAAAAAAACAAAAFWluZmUCAAAAAAEAAGh2YzEAAAAAFWluZmUCAAABAAIAAEV4aWYAAAAALGlsb2MAAAAARAAAAgABAAAAAQAAAeIAAAAYAAIAAAABAAAB+gAAAEYAAADBaXBycAAAAKNpcGNvAAAAFGlzcGUAAAAAAAAAQAAAAEAAAAB3aHZjQwEBQAAAALAAAAAAAAPwAPz9+PgBAAsDoAABABhAAQwB//8BQAAAAwCwAAADAAADAAMqAkChAAEAKkIBAQFAAAADALAAAAMAAAMAA6AggQXKk7cuTcBDQIEAAAMAZAAAAwBkCKIAAQAHRAHAcYCbIAAAABBwaXhpAAAAAAMICAgAAAAWaXBtYQAAAAAAAAABAAEDAYIDAAAAGmlyZWYAAAAAAAAADmNkc2MAAgABAAEAAABAZnJlZQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAZm1kYXQAAAAUKAGvC8Aa/882G/gYzH0PfOAAATcAAAAASUkqAAgAAAADABoBBQABAAAAMgAAABsBBQABAAAAOgAAACgBAwABAAAAAgAAAAAAAABgAAAAAQAAAGAAAAABAAAA";
}
