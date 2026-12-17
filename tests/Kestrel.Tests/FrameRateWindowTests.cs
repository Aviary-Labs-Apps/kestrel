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

    private static void AddFrameStream(FrameRateWindow window, params long[] timestamps)
    {
        for (int i = 0; i < timestamps.Length; i++)
        {
            window.AddFrame(timestamps[i], timestamps[i] + 10);
        }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(240)]
    public void SteadyFrameStream_ComputesSnapshotStatistics(int fps)
    {
        var window = new FrameRateWindow();
        int frameCount = 5;
        double intervalMs = 1000.0 / fps;
        long intervalTicks = Ticks(intervalMs);
        long baseTick = Ticks(1_000_000.0);

        var timestamps = new long[frameCount];
        for (int i = 0; i < frameCount; i++)
            timestamps[i] = baseTick + intervalTicks * i;

        AddFrameStream(window, timestamps);

        long now = timestamps[^1] + 110;
        var snapshot = window.ComputeSnapshot(now);
        Assert.NotNull(snapshot);
        Assert.True(snapshot.HasData);

        Assert.Equal(fps, snapshot.AverageFps, 1);
        Assert.Equal(1000.0 / fps, snapshot.AverageFrameTimeMs, 2);
        Assert.Equal(fps, snapshot.OnePercentLowFps, 1);
        Assert.Equal(fps, snapshot.PointOnePercentLowFps, 1);
        Assert.Equal(fps, snapshot.MaxFps, 1);
        Assert.Equal(frameCount - 1, snapshot.RecentFrameTimesMs.Count);

        foreach (double frameTimeMs in snapshot.RecentFrameTimesMs)
            Assert.Equal(intervalMs, frameTimeMs, 2);

        // ComputeFps delegates to ComputeSnapshot.
        double? fpsFromCompute = window.ComputeFps(now);
        Assert.NotNull(fpsFromCompute);
        Assert.Equal(snapshot.AverageFps, fpsFromCompute.Value);
    }

    [Fact]
    public void FrameStreamWithStutterSpikes_ReflectsLowPercentiles()
    {
        var window = new FrameRateWindow();
        double intervalMs = 1000.0 / 120.0;
        long intervalTicks = Ticks(intervalMs);
        long baseTick = Ticks(1_000_000.0);
        int frameCount = 100;

        var timestamps = new long[frameCount + 1];
        for (int i = 0; i < frameCount; i++)
            timestamps[i] = baseTick + intervalTicks * i;
        timestamps[frameCount] = baseTick + intervalTicks * (frameCount - 1) + Ticks(40.0);

        AddFrameStream(window, timestamps);

        long now = timestamps[^1] + 110;
        var snapshot = window.ComputeSnapshot(now);
        Assert.NotNull(snapshot);

        // 100 frame-time deltas: 99 of ~8.33 ms and one 40 ms stutter spike.
        Assert.Equal(100, snapshot.RecentFrameTimesMs.Count);
        Assert.Equal(25.0, snapshot.OnePercentLowFps, 1);
        Assert.Equal(25.0, snapshot.PointOnePercentLowFps, 1);
        Assert.True(snapshot.AverageFps > snapshot.OnePercentLowFps);
        Assert.True(snapshot.AverageFps > snapshot.PointOnePercentLowFps);
    }

    [Fact]
    public void DuplicateBurst_DoesNotProduceBogusMaxFps()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(1_000_000.0);
        long[] timestamps =
        {
            baseTick,
            baseTick,
            baseTick + Ticks(0.1),
            baseTick + intervalTicks,
            baseTick + 2 * intervalTicks,
        };

        AddFrameStream(window, timestamps);

        long now = timestamps[^1] + 110;
        var snapshot = window.ComputeSnapshot(now);
        Assert.NotNull(snapshot);

        // Duplicate bursts (dt < 0.2 ms) are coalesced: only 2 valid deltas remain.
        Assert.Equal(2, snapshot.RecentFrameTimesMs.Count);
        Assert.True(snapshot.MaxFps <= 5000.0);
        Assert.Equal(60.0, snapshot.AverageFps, 1);
    }

    [Fact]
    public void ResetSessionMax_ClearsSessionMaxWithoutBreakingAccumulation()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(1_000_000.0);

        window.AddFrame(baseTick, baseTick + 10);
        window.AddFrame(baseTick + intervalTicks, baseTick + 20);
        window.AddFrame(baseTick + 2 * intervalTicks, baseTick + 30);

        long now = baseTick + 40;
        var snapshot = window.ComputeSnapshot(now);
        Assert.NotNull(snapshot);
        Assert.Equal(60.0, snapshot.MaxFps, 1);

        window.ResetSessionMax();
        Assert.Equal(0.0, window.SessionMaxFps);
        Assert.True(window.HasFrames);

        // Ongoing frame accumulation is unaffected by the session-max reset.
        window.AddFrame(baseTick + 3 * intervalTicks, baseTick + 40);
        var snapshot2 = window.ComputeSnapshot(baseTick + 50);
        Assert.NotNull(snapshot2);
        Assert.Equal(60.0, snapshot2.AverageFps, 1);
    }

    [Fact]
    public void Reset_ClearsFrameTimeBufferAndSessionMax()
    {
        var window = new FrameRateWindow();
        long intervalTicks = Ticks(1000.0 / 60.0);
        long baseTick = Ticks(1_000.0);

        window.AddFrame(baseTick, baseTick + 10);
        window.AddFrame(baseTick + intervalTicks, baseTick + 20);
        var snapshot = window.ComputeSnapshot(baseTick + 30);
        Assert.NotNull(snapshot);
        Assert.Single(snapshot.RecentFrameTimesMs);

        window.Reset();
        Assert.False(window.HasFrames);
        Assert.Null(window.ComputeSnapshot(baseTick + 100));
        Assert.Equal(0.0, window.SessionMaxFps);

        // Accumulation restarts cleanly after reset.
        window.AddFrame(baseTick, baseTick + 10);
        window.AddFrame(baseTick + intervalTicks, baseTick + 20);
        var snapshot2 = window.ComputeSnapshot(baseTick + 30);
        Assert.NotNull(snapshot2);
        Assert.Single(snapshot2.RecentFrameTimesMs);
    }

    [Fact]
    public void Snapshot_RecentFrameTimesMs_CappedAtLatest120()
    {
        var window = new FrameRateWindow();
        long baseTick = Ticks(1_000_000.0);
        long step = Ticks(1.0);
        int frameCount = 130;

        for (int i = 0; i < frameCount; i++)
            window.AddFrame(baseTick + step * i, baseTick + 10 + i);

        long now = baseTick + step * (frameCount - 1) + 110;
        var snapshot = window.ComputeSnapshot(now);
        Assert.NotNull(snapshot);
        // 129 frame-time deltas exist, but only the latest 120 are exposed.
        Assert.Equal(120, snapshot.RecentFrameTimesMs.Count);
        foreach (double frameTimeMs in snapshot.RecentFrameTimesMs)
            Assert.Equal(1.0, frameTimeMs, precision: 2);
    }
}
