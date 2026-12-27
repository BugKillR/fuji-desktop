using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FujiDesktop.App;

/// <summary>A photo as it came from the camera, kept so that it can be shown larger without asking the camera again.</summary>
public sealed record Original(byte[] Data, int Start, int Length, int Orientation)
{
    /// <summary>At most <paramref name="width"/> pixels on the camera's long side, and never more than the photo has.</summary>
    public ImageSource? Decode(int width)
    {
        try
        {
            var real = BitmapDecoder.Create(new MemoryStream(Data, Start, Length, writable: false), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            return Pictures.Decode(Data, Start, Length, Math.Min(width, real), Orientation);
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or OutOfMemoryException) { return null; }
    }
}

/// <summary>Loads pictures from a source. Runs on the source's worker thread.</summary>
public static class Pictures
{
    public static (ImageSource? Picture, ShotInfo? Info) LoadThumbnail(IPhotoSource source, PhotoFile file, bool lookInVideos = true)
    {
        if (source.ReadThumbnail(file) is byte[] small) return (Decode(small, 0, small.Length, 0, 1) is BitmapSource picture ? Turn(WithoutBars(picture), file.Orientation ?? 1) : null, null);
        if (file.Kind != FileKind.Video)
        {
            if (source.IsCamera) return (null, null);
            var (photo, about, _) = LoadPicture(source, file, 384);
            return (photo, about);
        }
        if (source.IsWireless || !lookInVideos) return (null, null);
        using var video = source.OpenRead(file);
        var (still, info) = VideoHeader.Read(video);
        return (still is not null && Decode(still, 0, still.Length, 0, 1) is BitmapSource frame ? WithoutBars(frame) : null, info);
    }

    /// <summary>The first part of a file, or all of it if it is shorter.</summary>
    public static byte[] ReadStart(IPhotoSource source, PhotoFile file, int most)
    {
        using var stream = source.OpenRead(file);
        var start = new byte[Math.Min(most, file.Size > 0 ? file.Size : most)];
        var got = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        return got == start.Length ? start : start[..got];
    }

    public static ShotInfo? LoadInfo(IPhotoSource source, PhotoFile file)
    {
        if (file.Kind is FileKind.Video or FileKind.Other) return null;
        using var stream = source.OpenRead(file);
        return PhotoMetadata.Read(stream);
    }

    public static (ImageSource? Picture, ShotInfo? Info, Original? Original) LoadPicture(IPhotoSource source, PhotoFile file, int width, Action<double>? progress = null)
    {
        if (file.Kind is FileKind.Video or FileKind.Other) return default;
        byte[] data;
        int start = 0, length;
        using (var stream = source.OpenRead(file))
        {
            if (file.Kind == FileKind.Raw)
            {
                var header = new byte[(int)Math.Min(PhotoMetadata.HeaderBytes, Math.Max(file.Size, 1024))];
                var got = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
                // A RAF holds a finished JPEG near its start, so the rest of the file is never read.
                if (PhotoMetadata.RafPreview(header.AsSpan(0, got)) is not var (offset, size)) return default;
                data = new byte[Math.Max(offset + size, got)];
                (start, length) = (offset, size);
                Array.Copy(header, data, got);
                if (got < start + length) stream.ReadAtLeast(data.AsSpan(got, start + length - got), start + length - got, throwOnEndOfStream: false);
            }
            else
            {
                var whole = new MemoryStream((int)Math.Clamp(file.Size, 1024, 200 << 20));
                var part = new byte[256 << 10];
                for (int read; (read = stream.Read(part, 0, part.Length)) > 0;)
                {
                    whole.Write(part, 0, read);
                    if (file.Size > 0) progress?.Invoke((double)whole.Length / file.Size);
                }
                data = whole.ToArray();
                length = data.Length;
            }
        }
        var info = PhotoMetadata.Read(data);
        var orientation = info?.Orientation ?? 1;
        return (Decode(data, start, length, width, orientation), info, new Original(data, start, length, orientation));
    }

    internal static ImageSource? Decode(byte[] data, int start, int length, int width, int orientation)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = new MemoryStream(data, start, length, writable: false);
            bitmap.EndInit();
            bitmap.Freeze();
            return Turn(bitmap, orientation);
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Cameras pad the 4:3 thumbnails of their 3:2 photos with black bars. Cuts those off, and nothing that isn't black.</summary>
    internal static BitmapSource WithoutBars(BitmapSource picture)
    {
        int width = picture.PixelWidth, height = picture.PixelHeight, bar = (height - width * 2 / 3) / 2;
        if (width * 3 != height * 4 || bar < 3) return picture;
        var pixels = new byte[width * height];
        new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0).CopyPixels(pixels, width, 0);
        // JPEG smears the photo's edge a little into the bar, so the row next to it doesn't count.
        bool Black(int from, int rows) => pixels.AsSpan(from * width, rows * width).IndexOfAnyExceptInRange((byte)0, (byte)20) < 0;
        if (!Black(0, bar - 2) || !Black(height - bar + 2, bar - 2)) return picture;
        var cut = new CroppedBitmap(picture, new System.Windows.Int32Rect(0, bar, width, height - 2 * bar));
        cut.Freeze();
        return cut;
    }

    public static ImageSource Turn(BitmapSource picture, int orientation)
    {
        var angle = orientation switch { 3 or 4 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 };
        var mirrored = orientation is 2 or 4 or 5 or 7;
        if (angle == 0 && !mirrored) return picture;
        var transform = new TransformGroup();
        if (mirrored) transform.Children.Add(new ScaleTransform(-1, 1));
        transform.Children.Add(new RotateTransform(angle));
        var turned = new TransformedBitmap(picture, transform);
        turned.Freeze();
        return turned;
    }
}
