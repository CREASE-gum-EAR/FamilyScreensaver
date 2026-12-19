using System.Buffers.Binary;
using System.Text;

namespace FamilyScreensaver.Tests;

/// <summary>
/// Builds a tiny MP4 with just the headers (no media data): one video track of the given size whose track
/// header carries the rotation matrix (a b / c d) that phones write for portrait or upside-down video.
/// </summary>
internal static class TestMp4
{
    public static byte[] Create(int width, int height, int a, int b, int c, int d)
    {
        byte[] ftyp = Box("ftyp", Ascii("isom"), U32(0x200), Ascii("isom"), Ascii("mp42"));

        byte[] mvhd = Box("mvhd", U32(0), U32(0), U32(0), U32(1000), U32(10_000),
            U32(0x00010000), U16(0x0100), new byte[10], Matrix(1, 0, 0, 1), new byte[24], U32(2));

        byte[] tkhd = Box("tkhd", U32(0x00000003), U32(0), U32(0), U32(1), U32(0), U32(10_000),
            new byte[8], U16(0), U16(0), U16(0), U16(0), Matrix(a, b, c, d),
            U32((uint)width << 16), U32((uint)height << 16));

        byte[] mdhd = Box("mdhd", U32(0), U32(0), U32(0), U32(1000), U32(10_000), U16(0x55C4), U16(0));
        byte[] hdlr = Box("hdlr", U32(0), U32(0), Ascii("vide"), new byte[12], new byte[] { 0 });
        byte[] mdia = Box("mdia", mdhd, hdlr);
        byte[] trak = Box("trak", tkhd, mdia);
        byte[] moov = Box("moov", mvhd, trak);
        return Concat(ftyp, moov);
    }

    private static byte[] Matrix(int a, int b, int c, int d) => Concat(
        I32(a << 16), I32(b << 16), U32(0),
        I32(c << 16), I32(d << 16), U32(0),
        U32(0), U32(0), U32(0x40000000));

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] body = Concat(parts);
        return Concat(U32((uint)(body.Length + 8)), Ascii(type), body);
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] U16(ushort v)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, v);
        return bytes;
    }

    private static byte[] U32(uint v)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, v);
        return bytes;
    }

    private static byte[] I32(int v)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, v);
        return bytes;
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
