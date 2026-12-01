namespace Dako;

internal interface IScheduler
{
    IDisposable Every(TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> job);
    IDisposable At(DateTimeOffset due, Action job);
}

internal sealed class Scheduler : IScheduler, IDisposable
{
    private readonly object gate = new();
    private readonly TimeProvider time;
    private readonly ITimer timer;
    private readonly Action<Exception> reportError;
    private readonly PriorityQueue<Occurrence, long> deadlines = new();
    private readonly PriorityQueue<Occurrence, long> eligible = new();
    private readonly HashSet<Job> jobs = [];
    private bool disposed;

    internal Scheduler(TimeProvider? timeProvider = null, Action<Exception>? reportError = null)
    {
        time = timeProvider ?? TimeProvider.System;
        this.reportError = reportError ?? (_ => { });
        timer = time.CreateTimer(_ => Wake(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public IDisposable Every(TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> job)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(tolerance, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(tolerance, period);
        return Add(time.GetUtcNow() + period, period, tolerance, job);
    }

    public IDisposable At(DateTimeOffset due, Action job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return Add(due, TimeSpan.Zero, TimeSpan.Zero, _ =>
        {
            job();
            return ValueTask.CompletedTask;
        });
    }

    private Job Add(DateTimeOffset due, TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var job = new Job(this, period, tolerance, action);
            jobs.Add(job);
            Enqueue(job, due);
            Arm();
            return job;
        }
    }

    private void Enqueue(Job job, DateTimeOffset due)
    {
        var occurrence = new Occurrence(job, due);
        job.Next = occurrence;
        deadlines.Enqueue(occurrence, due.UtcTicks);
        eligible.Enqueue(occurrence, due.UtcTicks - job.Tolerance.Ticks);
    }

    private static void Prune(PriorityQueue<Occurrence, long> queue)
    {
        while (queue.TryPeek(out var occurrence, out _) && occurrence.Job.Next != occurrence)
            queue.Dequeue();
    }

    private void Arm()
    {
        Prune(deadlines);
        Prune(eligible);
        Compact(deadlines);
        Compact(eligible);
        var delay = deadlines.TryPeek(out var next, out _) ? next.Due - time.GetUtcNow() : Timeout.InfiniteTimeSpan;
        if (next is not null)
            delay = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(delay.TotalMilliseconds), 0, int.MaxValue));
        timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void Compact(PriorityQueue<Occurrence, long> queue)
    {
        if (queue.Count <= jobs.Count * 2 + 32)
            return;
        var active = queue.UnorderedItems.Where(item => item.Element.Job.Next == item.Element).ToArray();
        queue.Clear();
        queue.EnqueueRange(active);
    }

    private void Wake()
    {
        List<Occurrence> batch = [];
        lock (gate)
        {
            if (disposed)
                return;
            var now = time.GetUtcNow().UtcTicks;
            Prune(deadlines);
            if (deadlines.TryPeek(out _, out var first) && first <= now)
            {
                while (eligible.TryPeek(out var occurrence, out var ready) && ready <= now)
                {
                    eligible.Dequeue();
                    if (occurrence.Job.Next != occurrence)
                        continue;
                    occurrence.Job.Next = null;
                    occurrence.Job.Running = true;
                    batch.Add(occurrence);
                }
            }
            Arm();
        }
        foreach (var occurrence in batch)
            _ = Run(occurrence);
    }

    private async Task Run(Occurrence occurrence)
    {
        var job = occurrence.Job;
        try
        {
            if (!Volatile.Read(ref disposed) && !job.Token.IsCancellationRequested)
                await job.Action(job.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested) { }
        catch (Exception error) { reportError(error); }
        finally
        {
            lock (gate)
            {
                job.Running = false;
                if (!job.Cancelled && !disposed && job.Period > TimeSpan.Zero)
                {
                    var next = occurrence.Due + job.Period;
                    var now = time.GetUtcNow();
                    if (next <= now)
                        next = now + job.Period;
                    Enqueue(job, next);
                    Arm();
                }
                else
                {
                    jobs.Remove(job);
                    if (!job.Cancelling)
                        job.Source.Dispose();
                }
            }
        }
    }

    private void Cancel(Job job)
    {
        lock (gate)
        {
            if (!jobs.Remove(job))
                return;
            job.Cancelled = job.Cancelling = true;
            job.Next = null;
            if (!disposed)
                Arm();
        }
        try { job.Source.Cancel(); }
        catch (AggregateException error) { reportError(error); }
        finally
        {
            lock (gate)
            {
                job.Cancelling = false;
                if (!job.Running)
                    job.Source.Dispose();
            }
        }
    }

    public void Dispose()
    {
        Job[] pending;
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            timer.Dispose();
            deadlines.Clear();
            eligible.Clear();
            pending = jobs.ToArray();
        }
        foreach (var job in pending)
            Cancel(job);
    }

    private sealed record Occurrence(Job Job, DateTimeOffset Due);

    private sealed class Job(Scheduler owner, TimeSpan period, TimeSpan tolerance,
        Func<CancellationToken, ValueTask> action) : IDisposable
    {
        internal CancellationTokenSource Source { get; } = new();
        internal CancellationToken Token => Source.Token;
        internal TimeSpan Period { get; } = period;
        internal TimeSpan Tolerance { get; } = tolerance;
        internal Func<CancellationToken, ValueTask> Action { get; } = action;
        internal Occurrence? Next { get; set; }
        internal bool Running { get; set; }
        internal bool Cancelled { get; set; }
        internal bool Cancelling { get; set; }
        public void Dispose() => owner.Cancel(this);
    }
}
