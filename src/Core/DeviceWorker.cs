namespace FujiDesktop;

/// <summary>
/// Runs work for one source on its own threads. A camera answers one request at a time, so it gets
/// a single thread, and more urgent work (lower priority number) goes first.
/// </summary>
public sealed class DeviceWorker : IDisposable
{
    private sealed record Job(Action Run, Action Cancel);

    private readonly PriorityQueue<Job, (int Priority, long Order)> _jobs = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _sequence;
    private bool _stopped;

    public DeviceWorker(string name, int threads)
    {
        for (var i = 0; i < threads; i++)
        {
            var thread = new Thread(Loop) { IsBackground = true, Name = name };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
    }

    public Task<T> Run<T>(int priority, Func<T> work, bool newestFirst = false, CancellationToken cancel = default)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new Job(
            () =>
            {
                if (cancel.IsCancellationRequested) { completion.TrySetCanceled(cancel); return; }
                try { completion.TrySetResult(work()); }
                catch (OperationCanceledException) { completion.TrySetCanceled(); }
                catch (Exception error) { completion.TrySetException(error); }
            },
            () => completion.TrySetCanceled());
        lock (_jobs)
        {
            if (_stopped) { completion.TrySetCanceled(); return completion.Task; }
            var order = ++_sequence;
            _jobs.Enqueue(job, (priority, newestFirst ? -order : order));
            Monitor.Pulse(_jobs);
        }
        return completion.Task;
    }

    private void Loop()
    {
        while (true)
        {
            Job job;
            lock (_jobs)
            {
                while (_jobs.Count == 0)
                {
                    if (_stopped) return;
                    Monitor.Wait(_jobs);
                }
                job = _jobs.Dequeue();
            }
            job.Run();
        }
    }

    /// <summary>Drops waiting work, then runs <paramref name="last"/> once running work is done. The task ends after that.</summary>
    public Task Stop(Action last)
    {
        lock (_jobs)
        {
            if (_stopped) return _ended.Task;
            _stopped = true;
            while (_jobs.TryDequeue(out var job, out _)) job.Cancel();
            _jobs.Enqueue(new Job(() => { try { last(); } finally { _ended.TrySetResult(); } }, () => { }), (0, 0));
            Monitor.PulseAll(_jobs);
        }
        return _ended.Task;
    }

    public void Dispose() => Stop(() => { });
}
