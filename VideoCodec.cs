using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace UltraLightTCPlayer;

internal static class VideoCodec
{
    // MP4/MOV/M4V video sample descriptions: no decoding, external process or full-file scan.
    public static bool IsHevc(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return ContainsHevc(stream, stream.Length, 0);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool ContainsHevc(Stream stream, long end, int level)
    {
        if (level > 6) return false;
        Span<byte> header = stackalloc byte[8];
        while (end - stream.Position >= 8)
        {
            var start = stream.Position;
            stream.ReadExactly(header);
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header[4..]);
            if (size == 1)
            {
                if (end - stream.Position < 8) return false;
                stream.ReadExactly(header);
                size = BinaryPrimitives.ReadUInt64BigEndian(header);
            }
            else if (size == 0) size = (ulong)(end - start);
            if (size < (ulong)(stream.Position - start) || size > (ulong)(end - start)) return false;
            var boxEnd = start + (long)size;
            if (level == 6 && type is "hvc1" or "hev1" or "dvh1" or "dvhe") return true;
            if (type is "moov" or "trak" or "mdia" or "minf" or "stbl" or "stsd")
            {
                if (type == "stsd")
                {
                    if (boxEnd - stream.Position < 8) return false;
                    stream.Position += 8; // version/flags and sample entry count
                }
                if (ContainsHevc(stream, boxEnd, level + 1)) return true;
            }
            stream.Position = boxEnd;
        }
        return false;
    }
}
