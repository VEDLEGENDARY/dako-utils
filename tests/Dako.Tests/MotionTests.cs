using Dako.Core;

namespace Dako.Tests;

public sealed class MotionTests
{
    [Theory]
    [InlineData(.72)]
    [InlineData(1)]
    [InlineData(1.6)]
    public void RetargetPreservesPositionAndVelocity(double damping)
    {
        var spec = new SpringSpec(.38, damping);
        var original = spec.Retarget(6, -1.2, 10);
        var atTurn = original.Sample(.071);
        var reverse = spec.Retarget(atTurn.Value, atTurn.Velocity, 2);
        Assert.Equal(atTurn, reverse.Sample(0));
        var next = reverse.Sample(.000001);
        Assert.InRange(Math.Abs((next.Value - atTurn.Value) / .000001 - atTurn.Velocity), 0, .01);
        var settled = reverse.Sample(reverse.SettleTime(.001));
        Assert.True(reverse.IsSettled(settled.Value, settled.Velocity, .001));
        Assert.Equal(damping >= 1, spec.RestOvershoot == 0);
    }

    [Theory]
    [InlineData(.32, .75, .2945, .800)]
    [InlineData(.28, .70, .2564, .747)]
    [InlineData(.24, .82, .2119, .909)]
    public void AnalyticReplacementCanPreserveLegacyControlSteps(double response, double damping,
        double analyticResponse, double analyticDamping)
    {
        const double step = 1d / 240;
        double value = 0, speed = 0;
        double rate = Math.Tau / response;
        var fit = new SpringSpec(analyticResponse, analyticDamping).Retarget(0, 0, 1);
        for (int i = 1; i <= 160; i++)
        {
            speed += (rate * rate * (1 - value) - damping * 2 * rate * speed) * step;
            value += speed * step;
            Assert.InRange(Math.Abs(value - fit.Sample(i * step).Value), 0, .03);
        }
    }

    [Fact]
    public void IdleClockUnsubscribesAndMultipleClientsShareOneSubscription()
    {
        Action<TimeSpan>? frame = null;
        int subscriptions = 0, samples = 0;
        var clock = new FrameClock(tick => { frame = tick; subscriptions++; }, _ => frame = null);
        Action<TimeSpan> second = _ => samples++;
        Action<TimeSpan> first = _ => { samples++; clock.Stop(second); };
        clock.Start(first);
        clock.Start(second);
        Assert.Equal(1, subscriptions);
        Assert.Equal(1, clock.SubscriptionCount);
        var time = TimeSpan.FromSeconds(1);
        Assert.NotNull(frame);
        frame!(time);
        frame(time);
        Assert.Equal(1, samples);
        clock.Stop(first);
        Assert.Null(frame);
        Assert.Equal(0, clock.SubscriptionCount);
        clock.Start(first);
        frame!(time);
        Assert.Equal(2, samples);
    }

    [Fact]
    public void ShapeCanMergeSplitAndHandleEmptyInputs()
    {
        Span<MorphPoint> result = stackalloc MorphPoint[IslandShapeMorph.Capacity];
        var left = new MorphRect(0, 2, 34, 28);
        var right = new MorphRect(39, 0, 130, 32);
        var joined = IslandShapeMorph.Outline(left, right, .2, result);
        Assert.True(joined.First > 0);
        Assert.Equal(0, joined.Second);
        var detached = IslandShapeMorph.Outline(left, right, 1, result);
        Assert.True(detached.Second > 0);
        Assert.All(result[..(detached.First + detached.Second)].ToArray(),
            p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
        Assert.Equal((0, 0), IslandShapeMorph.Outline(default, default, double.NaN, result));
        Assert.Equal(0, IslandShapeMorph.Outline(default, right, 1, result).Second);
    }

    [Fact]
    public void MascotCompletesOneShotEventsAndResumesItsRestingMood()
    {
        var state = new MascotState(MascotMood.Idle);
        state = state.Update(MascotCue.LongIdle);
        Assert.Equal(MascotMood.Sleepy, state.Update(MascotCue.Blink).Mood);
        state = state.Update(MascotCue.Celebrate);
        Assert.Equal(MascotMood.Celebrate, state.Update(MascotCue.Look).Mood);
        Assert.Equal(MascotMood.Idle, state.Update(MascotCue.Finish).Mood);
    }
}
