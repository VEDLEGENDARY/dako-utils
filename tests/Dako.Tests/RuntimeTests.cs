namespace Dako.Tests;

public sealed class RuntimeTests
{
    [Fact]
    public void SchedulerGroupsReadyJobsAndCancelsOneShots()
    {
        var time = new TestClock();
        using var scheduler = new Scheduler(time);
        var ran = new List<string>();
        using var early = scheduler.At(time.GetUtcNow().AddSeconds(10), () => ran.Add("deadline"));
        using var grouped = scheduler.Every(TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(2), _ =>
        {
            ran.Add("grouped");
            return ValueTask.CompletedTask;
        });
        scheduler.At(time.GetUtcNow().AddSeconds(7), () => ran.Add("cancelled")).Dispose();
        time.Advance(TimeSpan.FromSeconds(9));
        Assert.Empty(ran);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, ran.Count);
        Assert.Contains("deadline", ran);
        Assert.Contains("grouped", ran);
        Assert.Equal(1, time.WakeCount);
    }

    [Fact]
    public void SchedulerResumesWithoutReplayingMissedIntervals()
    {
        var time = new TestClock();
        using var scheduler = new Scheduler(time);
        var runs = new List<DateTimeOffset>();
        var period = TimeSpan.FromMinutes(1);
        using var job = scheduler.Every(period, TimeSpan.Zero, _ =>
        {
            runs.Add(time.GetUtcNow());
            return ValueTask.CompletedTask;
        });

        time.Advance(period * 2);
        time.ResumeAfter(TimeSpan.FromHours(8));
        var resumed = time.GetUtcNow();
        Assert.Equal(2, runs.Count);
        scheduler.Rearm();
        time.Advance(TimeSpan.Zero);
        Assert.Equal(3, time.WakeCount);
        Assert.Equal(resumed, runs.Last());

        time.Advance(period - TimeSpan.FromSeconds(1));
        Assert.Equal(3, runs.Count);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(resumed + period, runs.Last());

        job.Dispose();
        time.Advance(period * 5);
        Assert.Equal(4, runs.Count);
        Assert.Equal(4, time.WakeCount);
    }

    [Fact]
    public void ClockRollbackKeepsIntervalsRunningAndMovesTheAbsoluteDeadline()
    {
        var time = new TestClock();
        using var scheduler = new Scheduler(time);
        int repeats = 0;
        bool oneShot = false;
        using var next = scheduler.At(time.GetUtcNow().AddMinutes(2), () => oneShot = true);
        using var repeating = scheduler.Every(TimeSpan.FromMinutes(1), TimeSpan.Zero, _ =>
        {
            repeats++;
            return ValueTask.CompletedTask;
        });
        time.Advance(TimeSpan.FromMinutes(1));
        time.AdjustUtc(TimeSpan.FromHours(-1));
        scheduler.Rearm();
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, repeats);
        Assert.False(oneShot);

        time.AdjustUtc(TimeSpan.FromHours(1));
        scheduler.Rearm();
        time.Advance(TimeSpan.Zero);
        Assert.True(oneShot);
        Assert.Equal(2, repeats);
    }

    [Fact]
    public void RelativeOneShotKeepsItsDelayAfterUtcRollback()
    {
        var time = new TestClock();
        using var scheduler = new Scheduler(time);
        var delay = TimeSpan.FromSeconds(10);
        int runs = 0;
        using var job = scheduler.After(delay, () => runs++);
        time.AdjustUtc(TimeSpan.FromHours(-1));
        scheduler.Rearm();
        time.Advance(delay - TimeSpan.FromSeconds(1));
        Assert.Equal(0, runs);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, runs);
        time.Advance(delay);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task AnAsyncJobDoesNotOverlapAndObservesCancellation()
    {
        var time = new TestClock();
        using var scheduler = new Scheduler(time);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int entries = 0;
        CancellationToken running = default;
        var job = scheduler.Every(TimeSpan.FromSeconds(1), TimeSpan.Zero, async token =>
        {
            entries++;
            running = token;
            await finish.Task;
        });
        time.Advance(TimeSpan.FromSeconds(1));
        time.Advance(TimeSpan.FromSeconds(18));
        Assert.Equal(1, entries);
        job.Dispose();
        Assert.True(running.IsCancellationRequested);
        finish.SetResult();
        await finish.Task;
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, entries);
    }

    [Fact]
    public void FeatureLifetimeStopsTheAdapterAfterItsLastWatcher()
    {
        var updates = new List<int>();
        int started = 0, stopped = 0;
        Action<int>? publish = null;
        var source = new StateSource<int>(0, next =>
        {
            started++;
            publish = next;
            return new Callback(() => stopped++);
        });
        using var feature = new FeatureContext();
        feature.Own(source.Watch(updates.Add));
        using var other = source.Watch(_ => { });
        publish!(3);
        publish(3);
        feature.Dispose();
        Assert.Equal(0, stopped);
        other.Dispose();
        publish(4);
        Assert.Equal(new[] { 3 }, updates);
        Assert.Equal(3, source.Current);
        Assert.Equal(1, started);
        Assert.Equal(1, stopped);
    }

    [Fact]
    public void IslandTransitionsRespectPointerPinAndTransientInteraction()
    {
        var state = new IslandStateMachine();
        Assert.Equal(IslandState.Hidden, state.State);
        state.Suppressed = false;
        Assert.Equal(IslandState.Collapsed, state.State);
        state.PointerInside = true;
        Assert.Equal(IslandState.Peeking, state.State);
        Assert.Equal(IslandTransition.None, state.HoverTransition(true, false));
        Assert.Equal(IslandTransition.Expand, state.HoverTransition(false, false));
        state.Expanded = true;
        state.PointerInside = false;
        Assert.Equal(IslandTransition.None, state.HoverTransition(false, true));
        Assert.Equal(IslandTransition.Collapse, state.HoverTransition(false, false));
        state.Pinned = true;
        Assert.Equal(IslandState.Pinned, state.State);
        Assert.Equal(IslandTransition.None, state.HoverTransition(false, false));
    }

    [Fact]
    public void IslandStaysClosedUntilThePointerLeavesAndReenters()
    {
        var state = new IslandStateMachine { Suppressed = false, Expanded = true, PointerInside = true };
        state.WaitForPointerReentry();
        state.Expanded = false;
        Assert.Equal(IslandTransition.None, state.HoverTransition(false, false));
        state.PointerInside = true;
        Assert.Equal(IslandTransition.None, state.HoverTransition(false, false));

        state.PointerInside = false;
        Assert.Equal(IslandTransition.None, state.HoverTransition(false, false));
        state.PointerInside = true;
        Assert.Equal(IslandTransition.Expand, state.HoverTransition(false, false));
    }

    [Fact]
    public void ActivityArbiterResolvesPreferencesAgainstCurrentActivities()
    {
        var available = IslandCompactActivity.Timer | IslandCompactActivity.Music | IslandCompactActivity.Downloads;
        Assert.Equal((IslandCompactActivity.Timer, IslandCompactActivity.None),
            ActivityArbiter.Resolve(available, IslandCompactActivity.Calendar, IslandCompactActivity.Music, true));
        Assert.Equal((IslandCompactActivity.Timer, IslandCompactActivity.Music),
            ActivityArbiter.Resolve(available, IslandCompactActivity.Timer, IslandCompactActivity.Music, true));
        Assert.Equal((IslandCompactActivity.Timer, IslandCompactActivity.None),
            ActivityArbiter.Resolve(available, IslandCompactActivity.Timer, IslandCompactActivity.Music, false));
    }

    [Fact]
    public void SnippetTriggerHandlesEditingAndDiscardsIncompleteComposition()
    {
        var trigger = new SnippetTrigger(4);
        Assert.False(trigger.Feed('a'));
        Assert.True(trigger.Feed(';'));
        Assert.True(trigger.Feed('A'));
        Assert.True(trigger.Feed('7'));
        Assert.True(trigger.Backspace());
        Assert.True(trigger.Feed('2'));
        Assert.Equal("A2", trigger.Take());
        Assert.Null(trigger.Take());

        foreach (int nativeResult in new[] { -1, 0, 2 })
        {
            Assert.True(trigger.Feed(';'));
            Assert.True(trigger.Feed('a'));
            Assert.False(trigger.Feed(SnippetTrigger.SingleCharacter(nativeResult, ';')));
            Assert.Null(trigger.Take());
        }

        Assert.True(trigger.Feed(SnippetTrigger.SingleCharacter(1, ';')));
        foreach (var key in "abcd") Assert.True(trigger.Feed(key));
        Assert.False(trigger.Feed('e'));
        Assert.False(trigger.Collecting);
        Assert.Null(trigger.Take());
    }

    [Fact]
    public void BoundedRankingAndCacheEvictOnlyTheirWorstEntries()
    {
        Assert.Equal(new[] { 1, 2, 3 }, TopResults.Select(new[] { 9, 3, 1, 8, 2, 6 }, 3, Comparer<int>.Default));
        var cache = new LruCache<int, int>(2);
        var calls = 0;
        int Create(int key) { calls++; return key * key; }
        Assert.Equal(1, cache.GetOrAdd(1, Create));
        Assert.Equal(4, cache.GetOrAdd(2, Create));
        Assert.Equal(1, cache.GetOrAdd(1, Create));
        Assert.Equal(9, cache.GetOrAdd(3, Create));
        Assert.Equal(4, cache.GetOrAdd(2, Create));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void RotationBoundsALegacyLogAndReusesOneArchive()
    {
        var directory = Directory.CreateTempSubdirectory("DakoLogTests-");
        try
        {
            var path = Path.Combine(directory.FullName, "dako.log");
            File.WriteAllBytes(path, new byte[128]);
            var log = new RotatingLog(path, 32);
            log.Append(new byte[24]);
            Assert.Equal(32, new FileInfo(path + ".1").Length);
            log.Append(new byte[24]);
            Assert.Equal(24, new FileInfo(path + ".1").Length);
            Assert.Equal(24, new FileInfo(path).Length);
            Assert.Equal(2, directory.GetFiles().Length);
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class Callback(Action action) : IDisposable { public void Dispose() => action(); }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        private long timestamp;
        private TestTimer? timer;
        internal int WakeCount { get; private set; }
        public override DateTimeOffset GetUtcNow() => now;
        public override long GetTimestamp() => timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        internal void AdjustUtc(TimeSpan delta) => now += delta;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            timer = new TestTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }
        internal void Advance(TimeSpan duration)
        {
            var end = timestamp + duration.Ticks;
            while (timer?.Due is { } due && due <= end)
            {
                now += TimeSpan.FromTicks(due - timestamp);
                timestamp = due;
                WakeCount++;
                timer.Fire();
            }
            now += TimeSpan.FromTicks(end - timestamp);
            timestamp = end;
        }
        internal void ResumeAfter(TimeSpan duration)
        {
            now += duration;
            timestamp += duration.Ticks;
            timer?.DelayForSleep(duration);
        }

        private sealed class TestTimer(TestClock clock, TimerCallback callback, object? state) : ITimer
        {
            internal long? Due { get; private set; }
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.timestamp + dueTime.Ticks;
                return true;
            }
            internal void DelayForSleep(TimeSpan duration) => Due += duration.Ticks;
            internal void Fire() { Due = null; callback(state); }
            public void Dispose() => Due = null;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
