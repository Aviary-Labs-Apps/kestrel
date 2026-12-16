namespace Kestrel.Tests;

using System.Diagnostics;
using Kestrel.Metrics;
using Xunit;

public sealed class FrameRateWindowTests
{
    private const double WindowMilliseconds = 1000.0;
    private const double StaleMilliseconds = 3000.0;

    private static long Ticks(double milliseconds)
    {
        return (long)Math.Round(Stopwatch.Frequency * milliseconds / 1000.0);
    }

    private static double ExpectedFps(long spanTicks, int intervals)
    {
        double averageFrameTimeMs = (spanTicks * 1000.0 / Stopwatch.Frequency) / intervals;
        return 1000.0 / averageFrameTimeMs;
    }

    [Fact]
    public void FewerThanTwoFrames_ReturnsNullAndHasFramesReflectsState()
    {
        var window = new FrameRateWindow();
        Assert.False(window.HasFrames);
        Assert.Null(window.ComputeFps(0));

        long tick = Ticks(1_000.0);
        window.AddFrame(tick, tick + 10);
        Assert.True(window.HasFrames);
        Assert.Null(window.ComputeFps(tick + 20));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void SteadyFrameStream_ComputesExpectedAverageFps(int fps)
    {
        var window = new FrameRateWindow();
        int frameCount = 4;
        double intervalMs = 1000.0 / fps;
        long intervalTicks = Ticks(intervalMs);
        long baseTick = Ticks(1_000_000.0);
        long received = baseTick + 10;

        for (int i = 0; i < frameCount; i++)
        {
            window.AddFrame(baseTick + intervalTicks * i, received + i);
        }

        Assert.True(window.HasFrames);
        double expected = ExpectedFps(intervalTicks * (frameCount - 1), frameCount - 1);
        double? actual = window.ComputeFps(received + 100);
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, 5);
    }

    [Fact]
    public void FrameTimestampsBehindNow_StillComputeFpsWhenReceivedTickIsRecent()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(5_000.0);
        long received = baseTick + 10;

        window.AddFrame(baseTick, received);
        window.AddFrame(baseTick + intervalTicks, received);

        // `now` is more than the 1,000 ms window behind the frame timestamps,
        // but the received ticks are recent (within the 3,000 ms staleness limit).
        long now = baseTick + Ticks(WindowMilliseconds + 500.0);
        Assert.True(now - baseTick > Ticks(WindowMilliseconds));
        Assert.True(now - received <= Ticks(StaleMilliseconds));

        double? fps = window.ComputeFps(now);
        Assert.NotNull(fps);
        double expected = ExpectedFps(intervalTicks, 1);
        Assert.Equal(expected, fps.Value, 5);
    }

    [Fact]
    public void ComputeFps_WhenNowMinusLastReceivedTickExceedsStaleLimit_ReturnsNullAndResets()
    {
        var window = new FrameRateWindow();
        long tick = Ticks(1_000.0);
        window.AddFrame(tick, tick + 10);
        Assert.True(window.HasFrames);

        // Fresh now: single frame, so null, but the window is not reset.
        Assert.Null(window.ComputeFps(tick + 500));
        Assert.True(window.HasFrames);

        long now = tick + 10 + Ticks(StaleMilliseconds) + 1;
        Assert.Null(window.ComputeFps(now));
        Assert.False(window.HasFrames);
    }

    [Fact]
    public void AddFrame_WithTimestampOlderThanWindow_IsIgnored()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(10_000.0);
        long received = baseTick + 10;

        window.AddFrame(baseTick, received);
        long ignored = baseTick - Ticks(WindowMilliseconds) - 1;
        window.AddFrame(ignored, received + 5);

        // The out-of-window frame was ignored: only one frame is recorded.
        Assert.Null(window.ComputeFps(received + 100));

        window.AddFrame(baseTick + intervalTicks, received + 10);

        Assert.True(window.HasFrames);
        double? fps = window.ComputeFps(received + 100);
        Assert.NotNull(fps);
        // Only the two in-window frames (baseTick and baseTick + intervalTicks) remain.
        double expected = ExpectedFps(intervalTicks, 1);
        Assert.Equal(expected, fps.Value, 5);
    }

    [Fact]
    public void AddFrame_WithIdenticalTimestamps_ComputeFpsReturnsNull()
    {
        var window = new FrameRateWindow();
        long tick = Ticks(1_000.0);
        window.AddFrame(tick, tick + 10);
        window.AddFrame(tick, tick + 20);
        Assert.True(window.HasFrames);
        Assert.Null(window.ComputeFps(tick + 30));
    }

    [Fact]
    public void Reset_ClearsAccumulatedSamples()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(1_000.0);

        window.AddFrame(baseTick, baseTick + 10);
        window.AddFrame(baseTick + intervalTicks, baseTick + 20);
        Assert.True(window.HasFrames);

        window.Reset();
        Assert.False(window.HasFrames);
        Assert.Null(window.ComputeFps(baseTick + 1000));

        window.AddFrame(baseTick + 5, baseTick + 1010);
        Assert.True(window.HasFrames);
    }
}