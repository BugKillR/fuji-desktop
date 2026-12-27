using System.Buffers.Binary;
using System.Text;

namespace FujiDesktop;

/// <summary>Reads tag tables (IFDs) in Exif data and in Fujifilm maker notes. Never reads out of bounds.</summary>
internal sealed class TiffReader(byte[] data, int origin, bool littleEndian)
{
    internal readonly record struct Entry(ushort Type, int Count, int Offset);

    private static int SizeOf(ushort type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 0,
    };

    public Dictionary<ushort, Entry> ReadTable(long relativeOffset)
    {
        var entries = new Dictionary<ushort, Entry>();
        var start = origin + relativeOffset;
        if (relativeOffset < 0 || !Fits(start, 2)) return entries;
        var count = UInt16((int)start);
        for (var i = 0; i < count; i++)
        {
            var at = start + 2 + i * 12L;
            if (!Fits(at, 12)) break;
            var type = UInt16((int)at + 2);
            var items = UInt32((int)at + 4);
            var size = SizeOf(type);
            if (size == 0 || items == 0 || items > int.MaxValue / 8) continue;
            var bytes = (long)size * items;
            var valueAt = bytes <= 4 ? at + 8 : origin + (long)UInt32((int)at + 8);
            if (Fits(valueAt, bytes)) entries.TryAdd(UInt16((int)at), new Entry(type, (int)items, (int)valueAt));
        }
        return entries;
    }

    private bool Fits(long at, long length) => at >= 0 && length >= 0 && at + length <= data.Length;

    public ushort UInt16(int at) => littleEndian
        ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at))
        : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    public uint UInt32(int at) => littleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at))
        : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));

    public int? Integer(Dictionary<ushort, Entry> table, ushort tag, int index = 0)
    {
        if (!table.TryGetValue(tag, out var entry) || index >= entry.Count) return null;
        return entry.Type switch
        {
            1 or 7 => data[entry.Offset + index],
            6 => (sbyte)data[entry.Offset + index],
            3 => UInt16(entry.Offset + index * 2),
            8 => (short)UInt16(entry.Offset + index * 2),
            4 or 9 => unchecked((int)UInt32(entry.Offset + index * 4)),
            _ => null,
        };
    }

    public double? Fraction(Dictionary<ushort, Entry> table, ushort tag)
    {
        if (!table.TryGetValue(tag, out var entry) || entry.Type is not (5 or 10)) return null;
        var top = UInt32(entry.Offset);
        var bottom = UInt32(entry.Offset + 4);
        if (bottom == 0) return null;
        return entry.Type == 5 ? (double)top / bottom : (double)unchecked((int)top) / unchecked((int)bottom);
    }

    public string? Text(Dictionary<ushort, Entry> table, ushort tag)
    {
        if (!table.TryGetValue(tag, out var entry) || entry.Type != 2) return null;
        var text = Encoding.ASCII.GetString(data, entry.Offset, entry.Count);
        var end = text.IndexOf('\0');
        text = (end >= 0 ? text[..end] : text).Trim();
        return text.Length > 0 ? text : null;
    }
}
