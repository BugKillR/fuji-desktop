using System.Buffers.Binary;
using System.Globalization;

namespace FujiDesktop;

public enum Film
{
    Unknown, Provia, Velvia, Astia, ClassicChrome, RealaAce, ProNegHi, ProNegStd,
    ClassicNeg, NostalgicNeg, Eterna, EternaBleachBypass, Acros, Monochrome, Sepia,
}

public sealed record RecipeLine(string Label, string Value);

public sealed record FilmRecipe(Film Film, string FilmName, IReadOnlyList<RecipeLine> Lines)
{
    public string ToText() =>
        string.Join(Environment.NewLine, Lines.Select(line => $"{line.Label}: {line.Value}").Prepend($"Film simulation: {FilmName}"));
}

public sealed record ShotInfo(
    string? Model, int Orientation, DateTime? Taken, double? ExposureSeconds, double? Aperture,
    int? Iso, double? FocalLength, string? Lens, FilmRecipe? Recipe)
{
    public IEnumerable<string> ExposureParts()
    {
        var culture = CultureInfo.InvariantCulture;
        if (ExposureSeconds is > 0)
            yield return ExposureSeconds < 0.3
                ? $"1/{Math.Round(1 / ExposureSeconds.Value).ToString(culture)} s"
                : $"{ExposureSeconds.Value.ToString("0.#", culture)} s";
        if (Aperture is > 0) yield return $"f/{Aperture.Value.ToString("0.#", culture)}";
        if (Iso is > 0) yield return $"ISO {Iso}";
        if (FocalLength is > 0) yield return $"{FocalLength.Value.ToString("0.#", culture)} mm";
    }
}

/// <summary>Reads exposure data and Fujifilm's film settings from the start of a photo file.</summary>
public static class PhotoMetadata
{
    /// <summary>How much of a file is needed. Exif in a JPEG is at most 64 KB, and a RAF puts a short header first.</summary>
    public const int HeaderBytes = 72 * 1024;

    private static ReadOnlySpan<byte> RafMagic => "FUJIFILMCCD-RAW "u8;
    private static ReadOnlySpan<byte> ExifMagic => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> MakerMagic => "FUJIFILM"u8;

    public static ShotInfo? Read(Stream stream)
    {
        var buffer = new byte[HeaderBytes];
        var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return Read(length == buffer.Length ? buffer : buffer[..length]);
    }

    public static ShotInfo? Read(byte[] data)
    {
        var tiff = FindTiff(data);
        if (tiff < 0 || tiff + 8 > data.Length) return null;
        var little = data[tiff] == 'I';
        if (!little && data[tiff] != 'M') return null;

        var reader = new TiffReader(data, tiff, little);
        return Describe(data, reader, reader.ReadTable(reader.UInt32(tiff + 4)));
    }

    /// <summary>The same details as a photo's, as they are stored in a video: a table of tags without the usual header.</summary>
    internal static (byte[]? Picture, ShotInfo? Info) ReadVideoTags(byte[] data)
    {
        const int start = 16;
        if (data.Length < start + 8) return default;
        var reader = new TiffReader(data, start, littleEndian: true);
        var main = reader.ReadTable(0);
        if (main.Count == 0) return default;
        byte[]? picture = null;
        if (reader.Integer(main, 0x0201) is int at and >= 0 && reader.Integer(main, 0x0202) is int length and > 4 && (long)start + at + length <= data.Length
            && data[start + at] == 0xFF && data[start + at + 1] == 0xD8) picture = data[(start + at)..(start + at + length)];
        return (picture, Describe(data, reader, main));
    }

    private static ShotInfo Describe(byte[] data, TiffReader reader, Dictionary<ushort, TiffReader.Entry> main)
    {
        var exif = reader.Integer(main, 0x8769) is int exifAt ? reader.ReadTable((uint)exifAt) : [];

        DateTime? taken = DateTime.TryParseExact(
            reader.Text(exif, 0x9003) ?? reader.Text(main, 0x0132), "yyyy:MM:dd HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : null;

        return new ShotInfo(
            reader.Text(main, 0x0110),
            reader.Integer(main, 0x0112) is int turn and >= 1 and <= 8 ? turn : 1,
            taken,
            reader.Fraction(exif, 0x829A),
            reader.Fraction(exif, 0x829D),
            reader.Integer(exif, 0x8827),
            reader.Fraction(exif, 0x920A),
            reader.Text(exif, 0xA434),
            exif.TryGetValue(0x927C, out var maker) ? ReadMakerNote(data, maker) : null);
    }

    /// <summary>Finds the full-size JPEG preview stored inside a RAF file.</summary>
    public static (int Offset, int Length)? RafPreview(ReadOnlySpan<byte> header)
    {
        if (header.Length < 92 || !header.StartsWith(RafMagic)) return null;
        var offset = BinaryPrimitives.ReadUInt32BigEndian(header[84..]);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header[88..]);
        if (offset < 92 || offset > 1 << 20 || length < 4 || length > 200 << 20) return null;
        return ((int)offset, (int)length);
    }

    private static int FindTiff(byte[] data)
    {
        var start = RafPreview(data)?.Offset ?? 0;
        if (start + 4 <= data.Length && data[start] == 0xFF && data[start + 1] == 0xD8)
        {
            var at = start + 2;
            while (at + 4 <= data.Length && data[at] == 0xFF)
            {
                var marker = data[at + 1];
                if (marker is 0xD9 or 0xDA) return -1;
                var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 2));
                if (length < 2) return -1;
                if (marker == 0xE1 && data.AsSpan(at + 4).StartsWith(ExifMagic)) return at + 10;
                at += 2 + length;
            }
            return -1;
        }
        if (data.Length > 12 && data.AsSpan(4, 4).SequenceEqual("ftyp"u8))
        {
            // HEIF keeps Exif in a separate item. Fujifilm puts it near the front.
            var found = data.AsSpan().IndexOf("Exif\0\0II*\0"u8);
            if (found < 0) found = data.AsSpan().IndexOf("Exif\0\0MM\0*"u8);
            return found < 0 ? -1 : found + 6;
        }
        return -1;
    }

    private static FilmRecipe? ReadMakerNote(byte[] data, TiffReader.Entry note)
    {
        if (note.Count < 14 || !data.AsSpan(note.Offset).StartsWith(MakerMagic)) return null;
        // Fujifilm maker notes are always little-endian, with offsets counted from the note itself.
        var reader = new TiffReader(data, note.Offset, littleEndian: true);
        var tags = reader.ReadTable(reader.UInt32(note.Offset + 8));
        if (tags.Count == 0) return null;
        int? Value(ushort tag, int index = 0) => reader.Integer(tags, tag, index);

        var (film, filmName) = ReadFilm(Value(0x1401), Value(0x1003));
        var lines = new List<RecipeLine>();
        void Add(string label, string? value) { if (value is not null) lines.Add(new RecipeLine(label, value)); }

        Add("Dynamic range", DynamicRange(Value));
        Add("Grain", Grain(Value(0x1047), Value(0x104C)));
        Add("Color Chrome", Strength(Value(0x1048)));
        Add("Color Chrome FX Blue", Strength(Value(0x104E)));
        Add("White balance", WhiteBalance(Value(0x1002), Value(0x1005), Value(0x100A, 0), Value(0x100A, 1)));
        Add("Highlight", Tone(Value(0x1041)));
        Add("Shadow", Tone(Value(0x1040)));
        if (film is Film.Acros or Film.Monochrome)
        {
            Add("Mono warm/cool", Signed(Value(0x1049)));
            Add("Mono magenta/green", Signed(Value(0x104B)));
        }
        else
        {
            Add("Color", ColorLevel(Value(0x1003)));
        }
        Add("Sharpness", Sharpness(Value(0x1001)));
        Add("High ISO NR", NoiseReduction(Value(0x100E)));
        Add("Clarity", Value(0x100F) is int clarity ? Signed(clarity / 1000) : null);
        return new FilmRecipe(film, filmName, lines);
    }

    private static (Film, string) ReadFilm(int? mode, int? saturation)
    {
        // Black-and-white films are recorded in the saturation tag instead of the film tag.
        switch (saturation)
        {
            case 0x300: return (Film.Monochrome, "Monochrome");
            case 0x301: return (Film.Monochrome, "Monochrome + R filter");
            case 0x302: return (Film.Monochrome, "Monochrome + Ye filter");
            case 0x303: return (Film.Monochrome, "Monochrome + G filter");
            case 0x310: return (Film.Sepia, "Sepia");
            case 0x500: return (Film.Acros, "Acros");
            case 0x501: return (Film.Acros, "Acros + R filter");
            case 0x502: return (Film.Acros, "Acros + Ye filter");
            case 0x503: return (Film.Acros, "Acros + G filter");
        }
        return mode switch
        {
            0x000 => (Film.Provia, "Provia"),
            0x120 => (Film.Astia, "Astia"),
            0x200 or 0x400 => (Film.Velvia, "Velvia"),
            0x500 => (Film.ProNegStd, "Pro Neg. Std"),
            0x501 => (Film.ProNegHi, "Pro Neg. Hi"),
            0x600 => (Film.ClassicChrome, "Classic Chrome"),
            0x700 => (Film.Eterna, "Eterna"),
            0x800 => (Film.ClassicNeg, "Classic Neg."),
            0x900 => (Film.EternaBleachBypass, "Bleach Bypass"),
            0xA00 => (Film.NostalgicNeg, "Nostalgic Neg."),
            0xB00 => (Film.RealaAce, "Reala Ace"),
            int other => (Film.Unknown, $"Unknown film (0x{other:X})"),
            null => (Film.Unknown, "Not recorded"),
        };
    }

    private static string? DynamicRange(Func<ushort, int, int?> value)
    {
        var priority = value(0x1444, 0) is int auto and > 0 ? auto : value(0x1445, 0);
        if (priority is int level and > 0)
            return "D-Range Priority " + level switch { 1 => "weak", 2 => "strong", 3 => "plus", _ => level.ToString() };
        return value(0x1402, 0) switch
        {
            0x000 => value(0x140B, 0) is int chosen and > 0 ? $"Auto (DR{chosen})" : "Auto",
            0x001 => value(0x1403, 0) is int set and > 0 ? $"DR{set}" : null,
            0x100 => "DR100",
            0x200 => "DR200",
            0x201 => "DR400",
            _ => null,
        };
    }

    private static string? Strength(int? raw) => raw switch { 0 => "Off", 32 => "Weak", 64 => "Strong", _ => null };

    private static string? Grain(int? roughness, int? size)
    {
        var strength = Strength(roughness);
        if (strength is null or "Off") return strength;
        return size switch { 16 => $"{strength}, small", 32 => $"{strength}, large", _ => strength };
    }

    private static string? WhiteBalance(int? mode, int? kelvin, int? red, int? blue)
    {
        var name = mode switch
        {
            0x000 => "Auto",
            0x001 => "Auto, white priority",
            0x002 => "Auto, ambience priority",
            0x100 => "Daylight",
            0x200 => "Shade",
            0x300 => "Fluorescent 1",
            0x301 => "Fluorescent 2",
            0x302 => "Fluorescent 3",
            0x400 => "Incandescent",
            0x600 => "Underwater",
            0xF00 => "Custom 1",
            0xF01 => "Custom 2",
            0xF02 => "Custom 3",
            0xFF0 => kelvin is > 0 ? $"{kelvin} K" : "Color temperature",
            _ => null,
        };
        if (name is null || red is null || blue is null) return name;
        // Current cameras store each step of the shift as 20.
        if (red % 20 == 0 && blue % 20 == 0) (red, blue) = (red / 20, blue / 20);
        return red == 0 && blue == 0 ? name : $"{name}, R {Signed(red)} B {Signed(blue)}";
    }

    private static string? Tone(int? raw) => raw is int value ? Signed(-value / 16.0) : null;

    private static string? ColorLevel(int? raw) => raw switch
    {
        0x000 => "0", 0x080 => "+1", 0x100 => "+2", 0x0C0 => "+3", 0x0E0 => "+4",
        0x180 => "-1", 0x400 => "-2", 0x4C0 => "-3", 0x4E0 => "-4", _ => null,
    };

    private static string? Sharpness(int? raw) => raw switch
    {
        0x00 => "-4", 0x01 => "-3", 0x02 => "-2", 0x82 => "-1", 0x03 => "0",
        0x84 => "+1", 0x04 => "+2", 0x05 => "+3", 0x06 => "+4", _ => null,
    };

    private static string? NoiseReduction(int? raw) => raw switch
    {
        0x000 => "0", 0x180 => "+1", 0x100 => "+2", 0x1C0 => "+3", 0x1E0 => "+4",
        0x280 => "-1", 0x200 => "-2", 0x2C0 => "-3", 0x2E0 => "-4", _ => null,
    };

    private static string? Signed(double? value) =>
        value?.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
}
