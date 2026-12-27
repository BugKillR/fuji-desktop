using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using ImageSource = System.Windows.Media.ImageSource;
using PixelFormats = System.Windows.Media.PixelFormats;

namespace FujiDesktop.App;

/// <summary>The first picture of a video, in full quality. The one the camera stores is only 160 pixels wide.</summary>
internal static class VideoStill
{
    /// <summary>How much of a video's start holds its first picture. An X-E5 puts an index of about 5 MB in front of it.</summary>
    public const int Enough = 12 << 20;

    /// <summary>From the start of a video. Windows only opens files, so it goes through one that is deleted right away.</summary>
    public static async Task<ImageSource?> Read(byte[] start)
    {
        var path = Path.Combine(Path.GetTempPath(), $"FujiDesktop-{Guid.NewGuid():N}.mov");
        try
        {
            await File.WriteAllBytesAsync(path, start);
            return await Read(path);
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Windows clears its temporary folder */ }
        }
    }

    /// <summary>Null if Windows can't read this kind of video, which it reports in many ways.</summary>
    public static Task<ImageSource?> Read(string path) => Task.Run(async () =>
    {
        try
        {
            var film = new MediaComposition();
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var shown = await file.Properties.GetVideoPropertiesAsync();
            film.Clips.Add(await MediaClip.CreateFromFileAsync(file));
            var (width, height) = Fit(shown.Width, shown.Height, shown.Orientation is VideoOrientation.Rotate90 or VideoOrientation.Rotate270);
            using var still = await film.GetThumbnailAsync(TimeSpan.Zero, width, height, VideoFramePrecision.NearestKeyFrame);
            var data = new MemoryStream();
            await still.AsStreamForRead().CopyToAsync(data);
            return Pictures.Decode(data.GetBuffer(), 0, (int)data.Length, 0, 1);
        }
        catch (Exception) { return null; }
    });

    /// <summary>
    /// The size to ask for. Videos are stored in blocks, so 1080 lines come as 1088 of which the last 8 are empty and look green.
    /// Windows only leaves those out when it is told the exact size. It also draws no more than 1080 lines, and leaves the rest green.
    /// </summary>
    internal static (int Width, int Height) Fit(uint width, uint height, bool turned)
    {
        if (width == 0 || height == 0) return (1920, 1080);
        if (turned) (width, height) = (height, width);
        var scale = Math.Min(1, Math.Min(1920.0 / width, 1080.0 / height));
        return ((int)Math.Round(width * scale), (int)Math.Round(height * scale));
    }
}

/// <summary>
/// Plays a video from this PC into a picture. WPF's own player can't open the HEVC videos of current cameras, so this uses
/// the newer one in Windows and copies each picture over. Everything is reported on the window's thread.
/// </summary>
internal sealed class Film : IDisposable
{
    private readonly MediaPlayer _player;
    private readonly Dispatcher _dispatcher;
    private VideoFrame? _surface;
    private byte[] _pixels = [];
    private int _width, _height, _busy;
    private volatile bool _closed;
    private bool _ended;

    /// <summary>The first picture is there, it was paused by itself at the end, or its length became known.</summary>
    public event Action? Changed;
    public event Action<string>? Failed;

    public WriteableBitmap? Picture { get; private set; }
    public bool IsPlaying { get; private set; }

    public Film(string path, bool muted, Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _player = new MediaPlayer { IsVideoFrameServerEnabled = true, AutoPlay = false, IsMuted = muted };
        // Otherwise the keyboard's media keys and Windows' volume panel would show the app as a music player.
        _player.CommandManager.IsEnabled = false;
        _player.VideoFrameAvailable += OnFrame;
        _player.MediaOpened += (_, _) => Tell(() => Changed?.Invoke());
        _player.MediaEnded += (_, _) => Tell(() => { (IsPlaying, _ended) = (false, true); Changed?.Invoke(); });
        _player.MediaFailed += (_, e) => { var why = $"{e.Error} {e.ExtendedErrorCode?.HResult:X8} {e.ErrorMessage}".Trim(); Tell(() => Failed?.Invoke(why)); };
        _player.Source = MediaSource.CreateFromUri(new Uri(path));
    }

    public TimeSpan Length => _closed ? default : _player.PlaybackSession.NaturalDuration;

    public TimeSpan Position
    {
        get => _closed ? default : _ended ? Length : _player.PlaybackSession.Position;
        set { if (_closed) return; _ended = false; _player.PlaybackSession.Position = value; }
    }

    public void Play()
    {
        if (_ended) Position = TimeSpan.Zero;
        IsPlaying = true;
        _player.Play();
    }

    public void Pause()
    {
        IsPlaying = false;
        _player.Pause();
    }

    private void Tell(Action what) => _dispatcher.BeginInvoke(() => { if (!_closed) what(); });

    // Runs on the player's own thread. A picture that comes while the last one is still being copied is left out.
    private async void OnFrame(MediaPlayer player, object args)
    {
        if (_closed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (_surface is null)
            {
                double width = player.PlaybackSession.NaturalVideoWidth, height = player.PlaybackSession.NaturalVideoHeight;
                var scale = Math.Min(1, Math.Min(1920 / width, 1920 / height));
                (_width, _height) = (Math.Max(2, (int)(width * scale) & ~1), Math.Max(2, (int)(height * scale) & ~1));
                _pixels = new byte[_width * _height * 4];
                _surface = VideoFrame.CreateAsDirect3D11SurfaceBacked(DirectXPixelFormat.B8G8R8A8UIntNormalized, _width, _height);
            }
            player.CopyFrameToVideoSurface(_surface.Direct3DSurface);
            using (var copy = await SoftwareBitmap.CreateCopyFromSurfaceAsync(_surface.Direct3DSurface, BitmapAlphaMode.Ignore))
                copy.CopyToBuffer(_pixels.AsBuffer());
            await _dispatcher.InvokeAsync(() =>
            {
                if (_closed) return;
                var first = Picture is null;
                Picture ??= new WriteableBitmap(_width, _height, 96, 96, PixelFormats.Bgr32, null);
                Picture.WritePixels(new Int32Rect(0, 0, _width, _height), _pixels, _width * 4, 0);
                if (first) Changed?.Invoke();
            }, DispatcherPriority.Render);
        }
        catch (Exception error)
        {
            // A picture may still be on its way while the film is being closed.
            if (!_closed) Tell(() => Failed?.Invoke(error.Message));
        }
        finally
        {
            if (_closed) _surface?.Dispose();
            Volatile.Write(ref _busy, 0);
        }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        IsPlaying = false;
        _player.VideoFrameAvailable -= OnFrame;
        _player.Dispose();
        if (Interlocked.Exchange(ref _busy, 1) == 0) _surface?.Dispose();
    }
}
