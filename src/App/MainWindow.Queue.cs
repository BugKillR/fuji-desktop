using System.Diagnostics;
using System.Windows;

namespace FujiDesktop.App;

public sealed record QueueRow(string Name, string Size);

/// <summary>What is being imported, what comes next, and how fast it goes.</summary>
internal sealed class ImportQueue(IReadOnlyList<PhotoFile> files)
{
    private readonly Queue<(TimeSpan At, long Bytes)> _samples = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public IReadOnlyList<PhotoFile> Files { get; } = files;
    public long Total { get; } = files.Sum(file => file.Size);
    public int Index { get; private set; }
    public long Before { get; private set; }
    public PhotoFile Current => Files[Index];

    public void Start(int index, long before) => (Index, Before) = (index, before);

    public IReadOnlyList<QueueRow> Next(int count) => [.. Files.Skip(Index + 1).Take(count).Select(file => new QueueRow(file.Name, Shot.SizeOf(file.Size)))];

    /// <summary>Bytes per second over the last ten seconds, or null while that says too little.</summary>
    public double? Speed(long done) => Speed(done, _clock.Elapsed);

    internal double? Speed(long done, TimeSpan now)
    {
        _samples.Enqueue((now, done));
        while (_samples.Count > 2 && now - _samples.Peek().At > TimeSpan.FromSeconds(10)) _samples.Dequeue();
        var (from, bytes) = _samples.Peek();
        return now - from < TimeSpan.FromSeconds(1.5) || done <= bytes ? null : (done - bytes) / (now - from).TotalSeconds;
    }

    public static string TimeLeft(double seconds) => seconds switch
    {
        < 50 => "Less than a minute left",
        < 90 => "About a minute left",
        < 5400 => $"About {Math.Round(seconds / 60):0} minutes left",
        _ => $"About {seconds / 3600:0.#} hours left",
    };
}

/// <summary>The import queue in the side bar. A narrow window has no room for it and shows the percentage below instead.</summary>
public partial class MainWindow
{
    private ImportQueue? _queue;
    private (int Index, int Rows) _queueShown = (-1, 0);

    private void ShowQueue(ImportQueue queue, long done)
    {
        if (_queue != queue) { _queue = queue; _queueShown = (-1, 0); PlaceQueue(ActualWidth < NarrowBelow); }
        // Never claim to be done before the last file is checked and in its place.
        static string Percent(long part, long whole) => $"{(whole <= 0 ? 0 : Math.Clamp(part * 100 / whole, 0, 99))}%";
        ProgressMeter.Value = QueueMeter.Value = queue.Total > 0 ? Math.Min(1, (double)done / queue.Total) : 0;
        ProgressPercent.Text = QueuePercent.Text = Percent(done, queue.Total);
        QueueFilePercent.Text = Percent(done - queue.Before, queue.Current.Size);
        QueueTime.Text = queue.Speed(done) is double speed ? $"{ImportQueue.TimeLeft((queue.Total - done) / speed)}, {Shot.SizeOf((long)speed)}/s" : $"{Shot.SizeOf(queue.Total)} in all";

        // As many names as fit under the buttons, whatever the height of the window.
        var rows = Math.Clamp((int)((SideBar.ActualHeight - 530) / 21), 0, 8);
        if (_queueShown == (queue.Index, rows)) return;
        _queueShown = (queue.Index, rows);
        QueueTitle.Text = $"Importing {queue.Index + 1:N0} of {queue.Files.Count:N0}";
        QueueFile.Text = queue.Current.Name;
        var next = queue.Next(rows);
        QueueNext.ItemsSource = next;
        var more = queue.Files.Count - queue.Index - 1 - next.Count;
        QueueMore.Text = next.Count == 0 ? $"{Count(more, "file")} waiting" : $"and {more:N0} more";
        QueueMore.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PlaceQueue(bool narrow)
    {
        QueueCard.Visibility = _queue is not null && !narrow ? Visibility.Visible : Visibility.Collapsed;
        ProgressPercent.Visibility = _queue is not null && narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HideQueue()
    {
        _queue = null;
        PlaceQueue(false);
    }
}
