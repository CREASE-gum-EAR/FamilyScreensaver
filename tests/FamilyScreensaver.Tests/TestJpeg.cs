using System.Text;

namespace FamilyScreensaver.Tests;

/// <summary>Builds tiny but valid JPEG files with an EXIF block, for metadata reader tests.</summary>
internal static class TestJpeg
{
    public static byte[] Create(int width, int height, string? dateTimeOriginal = null, int? orientation = null,
        (double lat, double lon)? gps = null)
    {
        using var jpeg = new MemoryStream();
        jpeg.Write(new byte[] { 0xFF, 0xD8 }); // SOI

        if (dateTimeOriginal is not null || orientation is not null || gps is not null)
        {
            byte[] tiff = BuildTiff(dateTimeOriginal, orientation, gps);
            byte[] exifHeader = Encoding.ASCII.GetBytes("Exif\0\0");
            int length = 2 + exifHeader.Length + tiff.Length;
            jpeg.Write(new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length });
            jpeg.Write(exifHeader);
            jpeg.Write(tiff);
        }

        // SOF0 frame header: precision, height, width, 3 components.
        jpeg.Write(new byte[]
        {
            0xFF, 0xC0, 0x00, 0x11, 0x08,
            (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
            0x03, 0x01, 0x11, 0x00, 0x02, 0x11, 0x00, 0x03, 0x11, 0x00,
        });
        jpeg.Write(new byte[] { 0xFF, 0xD9 }); // EOI
        return jpeg.ToArray();
    }

    private sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Data);

    private const ushort Ascii = 2, Short = 3, Long = 4, Rational = 5;

    private static byte[] BuildTiff(string? dateTimeOriginal, int? orientation, (double lat, double lon)? gps)
    {
        // Layout: header | IFD0 | Exif IFD | GPS IFD | out-of-line values. Offsets are from the TIFF start.
        var ifd0 = new List<Entry>();
        var exif = new List<Entry>();
        var gpsEntries = new List<Entry>();

        if (orientation is { } o)
            ifd0.Add(new Entry(0x0112, Short, 1, BitConverter.GetBytes((ushort)o)));
        if (dateTimeOriginal is not null)
            exif.Add(new Entry(0x9003, Ascii, 20, Encoding.ASCII.GetBytes(dateTimeOriginal.PadRight(19)[..19] + "\0")));
        if (gps is { } g)
        {
            gpsEntries.Add(new Entry(0x0001, Ascii, 2, Encoding.ASCII.GetBytes(g.lat >= 0 ? "N\0" : "S\0")));
            gpsEntries.Add(new Entry(0x0002, Rational, 3, Dms(Math.Abs(g.lat))));
            gpsEntries.Add(new Entry(0x0003, Ascii, 2, Encoding.ASCII.GetBytes(g.lon >= 0 ? "E\0" : "W\0")));
            gpsEntries.Add(new Entry(0x0004, Rational, 3, Dms(Math.Abs(g.lon))));
        }

        // Pointer entries in IFD0 (values patched once offsets are known).
        if (exif.Count > 0)
            ifd0.Add(new Entry(0x8769, Long, 1, new byte[4]));
        if (gpsEntries.Count > 0)
            ifd0.Add(new Entry(0x8825, Long, 1, new byte[4]));
        ifd0.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        static int IfdSize(List<Entry> entries) => entries.Count == 0 ? 0 : 2 + entries.Count * 12 + 4;

        int ifd0Offset = 8;
        int exifOffset = ifd0Offset + IfdSize(ifd0);
        int gpsOffset = exifOffset + IfdSize(exif);
        int dataOffset = gpsOffset + IfdSize(gpsEntries);

        for (int i = 0; i < ifd0.Count; i++)
        {
            if (ifd0[i].Tag == 0x8769)
                ifd0[i] = ifd0[i] with { Data = BitConverter.GetBytes((uint)exifOffset) };
            if (ifd0[i].Tag == 0x8825)
                ifd0[i] = ifd0[i] with { Data = BitConverter.GetBytes((uint)gpsOffset) };
        }

        var output = new MemoryStream();
        var data = new MemoryStream();
        var writer = new BinaryWriter(output);
        writer.Write(Encoding.ASCII.GetBytes("II"));
        writer.Write((ushort)42);
        writer.Write((uint)ifd0Offset);

        void WriteIfd(List<Entry> entries)
        {
            if (entries.Count == 0)
                return;
            writer.Write((ushort)entries.Count);
            foreach (Entry e in entries)
            {
                writer.Write(e.Tag);
                writer.Write(e.Type);
                writer.Write(e.Count);
                if (e.Data.Length <= 4)
                {
                    var inline = new byte[4];
                    e.Data.CopyTo(inline, 0);
                    writer.Write(inline);
                }
                else
                {
                    writer.Write((uint)(dataOffset + data.Length));
                    data.Write(e.Data);
                }
            }
            writer.Write((uint)0); // no next IFD
        }

        WriteIfd(ifd0);
        WriteIfd(exif);
        WriteIfd(gpsEntries);
        writer.Flush();
        output.Write(data.ToArray());
        return output.ToArray();
    }

    private static byte[] Dms(double degrees)
    {
        int d = (int)degrees;
        double minutesFull = (degrees - d) * 60;
        int m = (int)minutesFull;
        uint s = (uint)Math.Round((minutesFull - m) * 60 * 10000);

        var bytes = new List<byte>();
        void Add(uint numerator, uint denominator)
        {
            bytes.AddRange(BitConverter.GetBytes(numerator));
            bytes.AddRange(BitConverter.GetBytes(denominator));
        }
        Add((uint)d, 1);
        Add((uint)m, 1);
        Add(s, 10000);
        return bytes.ToArray();
    }
}
