namespace Dako;

internal interface IScheduler
{
    IDisposable Every(TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> job);
    IDisposable After(TimeSpan delay, Action job);
    IDisposable At(DateTimeOffset due, Action job);
}

internal sealed class Scheduler : IScheduler, IDisposable
{
    private readonly object gate = new();
    private readonly TimeProvider time;
    private readonly ITimer timer;
    private readonly Action<Exception> reportError;
    private readonly long startTimestamp;
    private readonly Timeline monotonic = new();
    private readonly Timeline absolute = new();
    private readonly HashSet<Job> jobs = [];
    private bool disposed;

    internal Scheduler(TimeProvider? timeProvider = null, Action<Exception>? reportError = null)
    {
        time = timeProvider ?? TimeProvider.System;
        startTimestamp = time.GetTimestamp();
        this.reportError = reportError ?? (_ => { });
        timer = time.CreateTimer(_ => Wake(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public IDisposable Every(TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> job)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(tolerance, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(tolerance, period);
        return Add(monotonic, ElapsedTicks() + period.Ticks, period, tolerance, job);
    }

    public IDisposable After(TimeSpan delay, Action job)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        return Once(monotonic, ElapsedTicks() + delay.Ticks, job);
    }

    public IDisposable At(DateTimeOffset due, Action job) => Once(absolute, due.UtcTicks, job);

    private Job Once(Timeline timeline, long due, Action job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return Add(timeline, due, TimeSpan.Zero, TimeSpan.Zero, _ =>
        {
            job();
            return ValueTask.CompletedTask;
        });
    }

    private long ElapsedTicks() => time.GetElapsedTime(startTimestamp).Ticks;

    private Job Add(Timeline timeline, long due, TimeSpan period, TimeSpan tolerance, Func<CancellationToken, ValueTask> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var job = new Job(this, timeline, period, tolerance, action);
            jobs.Add(job);
            Enqueue(job, due);
            Arm();
            return job;
        }
    }

    private void Enqueue(Job job, long due)
    {
        var occurrence = new Occurrence(job, due);
        job.Next = occurrence;
        job.Timeline.Deadlines.Enqueue(occurrence, due);
        job.Timeline.Eligible.Enqueue(occurrence, due - job.Tolerance.Ticks);
    }

    private void Arm()
    {
        var ticks = Math.Min(monotonic.Delay(ElapsedTicks(), jobs.Count), absolute.Delay(time.GetUtcNow().UtcTicks, jobs.Count));
        var delay = ticks == long.MaxValue ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(
            Math.Clamp(Math.Ceiling(ticks / (double)TimeSpan.TicksPerMillisecond), 0, int.MaxValue));
        timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    internal void Rearm()
    {
        lock (gate)
        {
            if (!disposed)
                Arm();
        }
    }

    private void Wake()
    {
        List<Occurrence> batch = [];
        lock (gate)
        {
            if (disposed)
                return;
            var elapsed = ElapsedTicks();
            var utc = time.GetUtcNow().UtcTicks;
            if (monotonic.IsDue(elapsed) || absolute.IsDue(utc))
            {
                absolute.TakeReady(utc, batch);
                monotonic.TakeReady(elapsed, batch);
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
                    var next = occurrence.Due + job.Period.Ticks;
                    var now = ElapsedTicks();
                    if (next <= now)
                        next = now + job.Period.Ticks;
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
            monotonic.Clear();
            absolute.Clear();
            pending = jobs.ToArray();
        }
        foreach (var job in pending)
            Cancel(job);
    }

    private sealed record Occurrence(Job Job, long Due);

    private sealed class Timeline
    {
        internal PriorityQueue<Occurrence, long> Deadlines { get; } = new();
        internal PriorityQueue<Occurrence, long> Eligible { get; } = new();

        internal long Delay(long now, int jobCount)
        {
            Trim(Deadlines, jobCount);
            Trim(Eligible, jobCount);
            return Deadlines.TryPeek(out _, out var due) ? due - now : long.MaxValue;
        }

        internal bool IsDue(long now)
        {
            Prune(Deadlines);
            return Deadlines.TryPeek(out _, out var due) && due <= now;
        }

        internal void TakeReady(long now, List<Occurrence> batch)
        {
            while (Eligible.TryPeek(out var occurrence, out var ready) && ready <= now)
            {
                Eligible.Dequeue();
                if (occurrence.Job.Next != occurrence)
                    continue;
                occurrence.Job.Next = null;
                occurrence.Job.Running = true;
                batch.Add(occurrence);
            }
        }

        internal void Clear()
        {
            Deadlines.Clear();
            Eligible.Clear();
        }

        private static void Prune(PriorityQueue<Occurrence, long> queue)
        {
            while (queue.TryPeek(out var occurrence, out _) && occurrence.Job.Next != occurrence)
                queue.Dequeue();
        }

        private static void Trim(PriorityQueue<Occurrence, long> queue, int jobCount)
        {
            Prune(queue);
            if (queue.Count <= jobCount * 2 + 32)
                return;
            var active = queue.UnorderedItems.Where(item => item.Element.Job.Next == item.Element).ToArray();
            queue.Clear();
            queue.EnqueueRange(active);
        }
    }

    private sealed class Job(Scheduler owner, Timeline timeline, TimeSpan period, TimeSpan tolerance,
        Func<CancellationToken, ValueTask> action) : IDisposable
    {
        internal CancellationTokenSource Source { get; } = new();
        internal CancellationToken Token => Source.Token;
        internal Timeline Timeline { get; } = timeline;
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
