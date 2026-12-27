using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace FujiDesktop.App;

/// <summary>One press of the shutter: a JPEG, a RAW, both, or a video.</summary>
public sealed class Shot(IReadOnlyList<PhotoFile> files) : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;
    private ShotInfo? _info;
    private bool _selected, _current, _imported, _unreadable;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<PhotoFile> Files { get; } = files;

    /// <summary>The file shown on screen: the JPEG if there is one, because it is quickest to read.</summary>
    public PhotoFile Main { get; } = files.OrderBy(file => file.Kind switch
    {
        FileKind.Jpeg => 0, FileKind.Heif => 1, FileKind.Raw => 2, _ => 3,
    }).First();

    public string Name => Main.Stem;
    public DateTime? Taken => Main.Taken;
    public string? Time => Taken?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    public string Size { get; } = SizeOf(files.Sum(file => file.Size));
    public bool IsVideo => Main.Kind == FileKind.Video;
    public string Format { get; } = string.Join(" + ", files.Select(file => file.Kind switch
    {
        FileKind.Jpeg => "JPEG", FileKind.Heif => "HEIF", FileKind.Raw => "RAW", _ => "Video",
    }).Distinct().Order());

    public ImageSource? Thumbnail { get => _thumbnail; set { Set(ref _thumbnail, value); Changed(nameof(Placeholder)); } }
    public bool Unreadable { get => _unreadable; set { Set(ref _unreadable, value); Changed(nameof(Placeholder)); } }
    public string? Placeholder => _thumbnail is not null ? null : IsVideo ? "Video" : _unreadable ? "No preview" : null;

    public ShotInfo? Info
    {
        get => _info;
        set { Set(ref _info, value); Changed(nameof(FilmName)); Changed(nameof(SpokenName)); }
    }
    public string? FilmName => _info?.Recipe?.FilmName;

    public bool IsSelected { get => _selected; set { Set(ref _selected, value); Changed(nameof(SpokenName)); } }
    public bool IsCurrent { get => _current; set => Set(ref _current, value); }
    public bool IsImported { get => _imported; set { Set(ref _imported, value); Changed(nameof(SpokenName)); } }

    public string SpokenName =>
        $"{Name}, {Format}, {Size}{(FilmName is null ? "" : $", {FilmName}")}{(IsSelected ? ", selected" : "")}{(IsImported ? ", imported" : "")}";

    internal static string SizeOf(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 10L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        _ => $"{Math.Max(1, bytes >> 10)} KB",
    };

    /// <summary>How many views show this shot now. Work for shots scrolled out of sight is skipped.</summary>
    public int Showing { get; set; }
    public bool ThumbnailRequested { get; set; }

    public IEnumerable<PhotoFile> FilesFor(PairChoice choice)
    {
        var hasPicture = Files.Any(file => file.Kind is FileKind.Jpeg or FileKind.Heif);
        var hasRaw = Files.Any(file => file.Kind == FileKind.Raw);
        if (!hasPicture || !hasRaw || choice == PairChoice.Both) return Files;
        return Files.Where(file => (file.Kind == FileKind.Raw) == (choice == PairChoice.RawOnly));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }

    private void Changed(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class DayHeading(string title, IReadOnlyList<Shot> shots) : INotifyPropertyChanged
{
    private bool? _shown;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; } = title;
    public IReadOnlyList<Shot> Shots { get; set; } = shots;

    /// <summary>True when there is something to unselect.</summary>
    public bool HasSelection => (_shown = Shots.Any(shot => shot.IsSelected)).Value;

    public void SelectionChanged()
    {
        if (_shown is { } before && before != HasSelection) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSelection)));
    }
}

public sealed record Strip(IReadOnlyList<Shot> Shots);
