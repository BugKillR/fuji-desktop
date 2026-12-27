using System.Buffers.Binary;

namespace FujiDesktop;

/// <summary>
/// Fujifilm cameras put a small picture and the shooting details of a video near its start, in a box named MVTG.
/// An X-E5 puts it 5.4 MB into the file, so a video of several gigabytes needn't be read any further.
/// </summary>
public static class VideoHeader
{
    private const long Furthest = 32 << 20;

    public static (byte[]? Picture, ShotInfo? Info) Read(Stream stream)
    {
        var header = new byte[16];
        for (long at = 0; at < Furthest || stream.CanSeek;)
        {
            if (stream.ReadAtLeast(header.AsSpan(0, 8), 8, throwOnEndOfStream: false) < 8) return default;
            long size = BinaryPrimitives.ReadUInt32BigEndian(header), used = 8;
            var type = header.AsSpan(4, 4);
            if (size == 1)
            {
                if (stream.ReadAtLeast(header.AsSpan(8, 8), 8, throwOnEndOfStream: false) < 8) return default;
                (size, used) = (BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8)), 16);
            }
            if (size < used) return default;
            at += used;
            // What these two contain follows right after them, so there is nothing to skip.
            if (type.SequenceEqual("moov"u8) || type.SequenceEqual("udta"u8)) continue;
            var rest = size - used;
            if (type.SequenceEqual("MVTG"u8))
            {
                if (rest > 1 << 20) return default;
                var tags = new byte[rest];
                return stream.ReadAtLeast(tags, tags.Length, throwOnEndOfStream: false) == tags.Length ? PhotoMetadata.ReadVideoTags(tags) : default;
            }
            // Never read through the film itself to find out what comes after it.
            if (rest > (stream.CanSeek ? stream.Length - stream.Position : Furthest - at)) return default;
            Skip(stream, rest);
            at += rest;
        }
        return default;
    }

    private static void Skip(Stream stream, long count)
    {
        if (stream.CanSeek) { stream.Seek(count, SeekOrigin.Current); return; }
        var waste = new byte[256 << 10];
        for (int read; count > 0 && (read = stream.Read(waste, 0, (int)Math.Min(waste.Length, count))) > 0;) count -= read;
    }
}
