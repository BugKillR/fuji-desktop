using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FujiDesktop;

/// <summary>Builds photos with Exif and Fujifilm maker notes laid out the way the cameras write them.</summary>
static class Samples
{
    public readonly record struct Tag(ushort Id, ushort Type, int Count, byte[] Data);

    public static Tag Short(ushort id, params int[] v) => new(id, 3, v.Length, [.. v.SelectMany(x => BitConverter.GetBytes((ushort)x))]);
    public static Tag Long(ushort id, params int[] v) => new(id, 4, v.Length, [.. v.SelectMany(BitConverter.GetBytes)]);
    public static Tag SLong(ushort id, params int[] v) => new(id, 9, v.Length, [.. v.SelectMany(BitConverter.GetBytes)]);
    public static Tag SByte(ushort id, int v) => new(id, 6, 1, [unchecked((byte)(sbyte)v)]);
    public static Tag Text(ushort id, string v) => new(id, 2, v.Length + 1, Encoding.ASCII.GetBytes(v + "\0"));
    public static Tag Ratio(ushort id, int top, int bottom) => new(id, 5, 1, [.. BitConverter.GetBytes(top), .. BitConverter.GetBytes(bottom)]);
    public static Tag Raw(ushort id, byte[] v) => new(id, 7, v.Length, v);

    /// <summary>One tag table followed by its data. Offsets count from <paramref name="at"/> bytes before it.</summary>
    private static byte[] Table(int at, IEnumerable<Tag> tags)
    {
        var list = tags.OrderBy(t => t.Id).ToList();
        var head = new MemoryStream();
        var data = new MemoryStream();
        var dataAt = at + 2 + list.Count * 12 + 4;
        head.Write(BitConverter.GetBytes((ushort)list.Count));
        foreach (var tag in list)
        {
            head.Write(BitConverter.GetBytes(tag.Id));
            head.Write(BitConverter.GetBytes(tag.Type));
            head.Write(BitConverter.GetBytes(tag.Count));
            if (tag.Data.Length <= 4) { var inline = new byte[4]; tag.Data.CopyTo(inline, 0); head.Write(inline); }
            else
            {
                head.Write(BitConverter.GetBytes(dataAt + (int)data.Length));
                data.Write(tag.Data);
                if (data.Length % 2 == 1) data.WriteByte(0);
            }
        }
        head.Write(new byte[4]);
        return [.. head.ToArray(), .. data.ToArray()];
    }

    public static byte[] MakerNote(params Tag[] tags) => [.. "FUJIFILM"u8, .. BitConverter.GetBytes(12), .. Table(12, tags)];

    /// <summary>A video as an X-E5 writes it: a long index first, with a small picture and the shooting details at its end, then the film itself.</summary>
    public static byte[] Movie(byte[] picture, byte[] makerNote, DateTime taken, int index = 300_000, int film = 2_000_000, bool filmFirst = false)
    {
        static byte[] Box(string type, params byte[][] parts)
        {
            var body = parts.SelectMany(part => part).ToArray();
            var size = BitConverter.GetBytes(body.Length + 8);
            Array.Reverse(size);
            return [.. size, .. Encoding.Latin1.GetBytes(type), .. body];
        }
        byte[] Main(int exif, int at) => Table(0, [Text(0x010F, "FUJIFILM"), Text(0x0110, "X-E5"), Long(0x0201, at), Long(0x0202, picture.Length), Long(0x8769, exif)]);
        byte[] Details(int at) => Table(at, [Ratio(0x829A, 1, 50), Ratio(0x829D, 28, 10), Short(0x8827, 320), Text(0x9003, taken.ToString("yyyy:MM:dd HH:mm:ss")), Raw(0x927C, makerNote)]);
        var start = Main(0, 0).Length;
        var details = Details(start);
        byte[] tags = [.. new byte[16], .. Main(start, start + details.Length), .. details, .. picture];
        byte[] moov = Box("moov", Box("mvhd", new byte[100]), Box("trak", new byte[index]), Box("udta", Box("©fmt", new byte[18]), Box("MVTG", tags), Box("free", new byte[500])));
        byte[] mdat = Box("mdat", new byte[film]), ftyp = Box("ftyp", new byte[12]);
        return filmFirst ? [.. ftyp, .. mdat, .. moov] : [.. ftyp, .. moov, .. mdat];
    }

    public static byte[] Exif(byte[]? makerNote, DateTime taken, int orientation = 1, int iso = 400)
    {
        var stamp = taken.ToString("yyyy:MM:dd HH:mm:ss");
        List<Tag> exif = [Ratio(0x829A, 1, 250), Ratio(0x829D, 28, 10), Short(0x8827, iso), Text(0x9003, stamp), Ratio(0x920A, 230, 10), Text(0xA434, "XF23mmF2.8 R WR")];
        if (makerNote is not null) exif.Add(Raw(0x927C, makerNote));
        Tag[] Main(int exifAt) => [Text(0x010F, "FUJIFILM"), Text(0x0110, "X-E5"), Short(0x0112, orientation), Text(0x0132, stamp), Long(0x8769, exifAt)];
        var exifAt = 8 + Table(8, Main(0)).Length;
        return [.. "II*\0"u8, .. BitConverter.GetBytes(8), .. Table(8, Main(exifAt)), .. Table(exifAt, exif)];
    }

    public static byte[] WithExif(byte[] jpeg, byte[] tiff)
    {
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(tiff.Length + 8));
        return [0xFF, 0xD8, 0xFF, 0xE1, .. length, .. "Exif\0\0"u8, .. tiff, .. jpeg.AsSpan(2)];
    }

    public static byte[] Raf(byte[] jpeg, int rawBytes)
    {
        var header = new byte[148];
        "FUJIFILMCCD-RAW 0201FF000000X-E5"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(84), (uint)header.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(88), (uint)jpeg.Length);
        var raw = new byte[rawBytes];
        new Random(7).NextBytes(raw);
        return [.. header, .. jpeg, .. raw];
    }

    public static readonly (string Name, Tag[] Tags)[] Recipes =
    [
        ("Classic Chrome", [Short(0x1001, 0x82), Short(0x1002, 0x100), SLong(0x100A, 40, -100), Short(0x1003, 0x100), Short(0x100E, 0x2E0), SLong(0x100F, -2000),
            SLong(0x1040, 24), SLong(0x1041, -16), SLong(0x1047, 32), SLong(0x1048, 64), Short(0x104C, 16), SLong(0x104E, 32), Short(0x1401, 0x600), Short(0x1402, 1), Short(0x1403, 400)]),
        ("Reala Ace", [Short(0x1001, 3), Short(0x1002, 0), SLong(0x100A, 0, 0), Short(0x1003, 0), Short(0x100E, 0), SLong(0x100F, 0),
            SLong(0x1040, 0), SLong(0x1041, 0), SLong(0x1047, 0), SLong(0x1048, 0), Short(0x104C, 0), SLong(0x104E, 0), Short(0x1401, 0xB00), Short(0x1402, 0), Short(0x140B, 200)]),
        ("Acros + R filter", [Short(0x1001, 0x84), Short(0x1002, 0xFF0), Short(0x1005, 5200), SLong(0x100A, 0, 0), Short(0x1003, 0x501), Short(0x100E, 0x200), SLong(0x100F, 3000),
            SLong(0x1040, -48), SLong(0x1041, -32), SLong(0x1047, 64), SLong(0x1048, 0), SByte(0x1049, -2), SByte(0x104B, 3), Short(0x104C, 32), SLong(0x104E, 0), Short(0x1401, 0), Short(0x1444, 0), Short(0x1445, 2)]),
        ("Nostalgic Neg.", [Short(0x1001, 2), Short(0x1002, 2), SLong(0x100A, 60, -80), Short(0x1003, 0x0C0), Short(0x100E, 0x2E0), SLong(0x1040, 16), SLong(0x1041, 8), SLong(0x1047, 32), Short(0x104C, 32),
            SLong(0x1048, 32), SLong(0x104E, 64), Short(0x1401, 0xA00), Short(0x1402, 0x100)]),
        ("Velvia", [Short(0x1001, 4), Short(0x1002, 0x200), SLong(0x100A, 0, 0), Short(0x1003, 0x0E0), Short(0x1401, 0x200), Short(0x1402, 0x200)]),
        ("Classic Neg.", [Short(0x1001, 3), Short(0x1002, 0x400), SLong(0x100A, -20, 20), Short(0x1003, 0x180), Short(0x1401, 0x800), Short(0x1402, 0x201)]),
        ("Provia", [Short(0x1001, 3), Short(0x1002, 0), Short(0x1003, 0), Short(0x1401, 0), Short(0x1402, 0)]),
        ("Eterna", [Short(0x1001, 0), Short(0x1002, 1), Short(0x1003, 0x4E0), Short(0x1401, 0x700), Short(0x1402, 0x100)]),
    ];

    /// <summary>A small invented landscape, so the window can be judged with something like photos in it.</summary>
    public static byte[] Picture(int seed, int width = 1500, int height = 1000)
    {
        var random = new Random(seed);
        var hue = random.Next(6);
        (string Sky, string Low, string Far, string Near)[] looks =
        [
            ("#3E6E97", "#E9C9A0", "#4C6A72", "#26352F"), ("#7D93A6", "#F0DFC8", "#7F8F7A", "#3F4A35"), ("#1E2A44", "#E2794B", "#3B3448", "#15151F"),
            ("#A9C4D0", "#EEF1EC", "#8FA7A0", "#5B7350"), ("#56423D", "#DDAE6B", "#7A5138", "#2E211C"), ("#6E8FB0", "#D9E2E5", "#C4B59A", "#927A58"),
        ];
        Color Of(string c) => (Color)ColorConverter.ConvertFromString(c);
        var look = looks[hue];
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(new LinearGradientBrush(Of(look.Sky), Of(look.Low), 90), null, new Rect(0, 0, width, height));
            var sun = new Point(width * (0.2 + random.NextDouble() * 0.6), height * (0.2 + random.NextDouble() * 0.3));
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(210, 255, 243, 220)), null, sun, height * 0.05, height * 0.05);
            for (var layer = 0; layer < 3; layer++)
            {
                var mix = layer / 2.0;
                Color a = Of(look.Far), b = Of(look.Near);
                var color = Color.FromRgb((byte)(a.R + (b.R - a.R) * mix), (byte)(a.G + (b.G - a.G) * mix), (byte)(a.B + (b.B - a.B) * mix));
                var shape = new StreamGeometry();
                using (var pen = shape.Open())
                {
                    pen.BeginFigure(new Point(0, height), true, true);
                    double phase = random.NextDouble() * 6, lift = height * (0.52 + layer * 0.15);
                    for (var x = 0; x <= width; x += 10)
                        pen.LineTo(new Point(x, lift + Math.Sin(x / 170.0 + phase) * 34 + Math.Sin(x / 61.0 + phase * 2) * 13), false, false);
                    pen.LineTo(new Point(width, height), false, false);
                }
                draw.DrawGeometry(new SolidColorBrush(color), null, shape);
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}

/// <summary>Stands in for a camera: one request at a time, small stored thumbnails, and it can fail on demand.</summary>
sealed class FakeCamera(List<(PhotoFile File, byte[] Data, byte[]? Thumbnail)> files) : IPhotoSource
{
    private int _busy;
    public int Overlaps, Opened;
    public bool Disposed;
    public Func<PhotoFile, Stream, Stream>? Tamper;
    /// <summary>How many more requests are refused because another program is using the camera.</summary>
    public int Busy;

    public string Id => "fake";
    public string Name => "X-E5";
    public int? BatteryPercent => 82;
    public bool IsCamera => true;
    public IEnumerable<PhotoFile> Enumerate(CancellationToken cancel) => files.Select(item => item.File);

    public byte[]? ReadThumbnail(PhotoFile file)
    {
        if (Interlocked.Decrement(ref Busy) >= 0) throw new CameraBusyException();
        if (Interlocked.Increment(ref _busy) > 1) Interlocked.Increment(ref Overlaps);
        Thread.Sleep(2);
        Interlocked.Decrement(ref _busy);
        return files.First(item => item.File == file).Thumbnail;
    }

    public Stream OpenRead(PhotoFile file)
    {
        if (Interlocked.Decrement(ref Busy) >= 0) throw new CameraBusyException();
        if (Interlocked.Increment(ref _busy) > 1) Interlocked.Increment(ref Overlaps);
        Interlocked.Increment(ref Opened);
        Stream stream = new Tracked(files.First(item => item.File == file).Data, () => Interlocked.Decrement(ref _busy));
        return Tamper?.Invoke(file, stream) ?? stream;
    }

    public void Dispose() => Disposed = true;

    private sealed class Tracked(byte[] data, Action closed) : MemoryStream(data, writable: false)
    {
        private bool _done;
        protected override void Dispose(bool disposing) { if (!_done) { _done = true; closed(); } base.Dispose(disposing); }
    }
}
