namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Xunit;

public sealed class FrameGraphSeriesTests
{
    // ---------- Construction, capacity clamping ----------

    [Fact]
    public void Constructor_ClampsCapacityAndMaxFrameTime()
    {
        var series = new FrameGraphSeries(capacity: 5);
        Assert.Equal(16, series.Capacity);

        var series2 = new FrameGraphSeries(maxFrameTimeMs: 0.5);
        Assert.Equal(1.0, series2.MaxFrameTimeMs);
    }

    // ---------- Empty state ----------

    [Fact]
    public void EmptySeries_HasNoSamples()
    {
        var series = new FrameGraphSeries();
        Assert.Equal(0, series.Count);
        Assert.Equal(FrameGraphSeries.DefaultCapacity, series.Capacity);
        Assert.Equal(FrameGraphSeries.DefaultMaxFrameTimeMs, series.MaxFrameTimeMs);

        // Copying normalized points from an empty series must not throw.
        var destination = new SparklinePoint[4];
        series.CopyNormalizedPoints(destination);
    }

    // ---------- Single-sample state ----------

    [Fact]
    public void SingleSample_CopyNormalizedPoints_YUsesInvertedAxis()
    {
        var series = new FrameGraphSeries();
        series.Add(25.0);
        Assert.Equal(1, series.Count);

        var points = new SparklinePoint[1];
        series.CopyNormalizedPoints(points, width: 2.0, height: 4.0);
        Assert.Single(points);
        // A single sample has no oldest->newest span: X = 0.
        Assert.Equal(0.0, points[0].X);
        // t = 25 ms with max = 50 ms: Y = height - (25/50)*height = 2.0.
        Assert.Equal(2.0, points[0].Y, precision: 5);
    }

    // ---------- Multiple samples and coordinates ----------

    [Fact]
    public void MultipleSamples_CopiesNormalizedCoordinatesOldestToNewest()
    {
        var series = new FrameGraphSeries();
        series.Add(10.0);
        series.Add(20.0);
        series.Add(50.0);
        Assert.Equal(3, series.Count);

        var points = new SparklinePoint[3];
        series.CopyNormalizedPoints(points, width: 100.0, height: 40.0);
        // X spans 0..width left-to-right from oldest (0) to newest (width).
        Assert.Equal(0.0, points[0].X);
        Assert.Equal(50.0, points[1].X);
        Assert.Equal(100.0, points[2].X);
        // Y is inverted: t=10 -> 32, t=20 -> 24, t=max -> 0.
        Assert.Equal(32.0, points[0].Y, precision: 5);
        Assert.Equal(24.0, points[1].Y, precision: 5);
        Assert.Equal(0.0, points[2].Y, precision: 5);
    }

    [Fact]
    public void CopyNormalizedPoints_DestinationSmallerThanCount_CopiesOnlyDestinationLength()
    {
        var series = new FrameGraphSeries();
        series.Add(10.0);
        series.Add(20.0);
        series.Add(30.0);

        var destination = new SparklinePoint[2];
        series.CopyNormalizedPoints(destination, width: 1.0, height: 1.0);
        Assert.Equal(0.0, destination[0].X);
        Assert.Equal(0.5, destination[1].X, precision: 5);
    }

    // ---------- Ring wraparound ----------

    [Fact]
    public void RingWraparound_AfterCapacityOldestSamplesDropOffInOrder()
    {
        var series = new FrameGraphSeries(capacity: 16);
        Assert.Equal(16, series.Capacity);

        for (int i = 0; i < 20; i++)
            series.Add(i); // frame times 0..19 ms

        Assert.Equal(16, series.Count);
        // The first 4 samples (0..3) were dropped; 4..19 remain in order.
        for (int i = 0; i < 16; i++)
            Assert.Equal(i + 4, series[i]);
    }

    // ---------- Clamping ----------

    [Fact]
    public void Clamping_NegativeAndAboveCeiling_AreClamped()
    {
        var series = new FrameGraphSeries();
        series.Add(-5.0);
        series.Add(3.0);
        series.Add(75.0);
        series.Add(double.NaN);
        Assert.Equal(4, series.Count);
        Assert.Equal(0.0, series[0]);
        Assert.Equal(3.0, series[1]);
        Assert.Equal(50.0, series[2]);
        Assert.Equal(0.0, series[3]);

        var points = new SparklinePoint[4];
        series.CopyNormalizedPoints(points, width: 1.0, height: 1.0);
        // t=0 -> Y=height (bottom); t=3 -> Y=1-3/50=0.94; t=max -> Y=0 (top); NaN stored as 0 -> Y=height.
        Assert.Equal(1.0, points[0].Y, precision: 5);
        Assert.Equal(0.94, points[1].Y, precision: 5);
        Assert.Equal(0.0, points[2].Y, precision: 5);
        Assert.Equal(1.0, points[3].Y, precision: 5);
    }

    // ---------- AddRange ----------

    [Fact]
    public void AddRange_ReadOnlySpanAndEnumerable_BothAppendSamples()
    {
        var series = new FrameGraphSeries(capacity: 16);
        series.AddRange(new double[] { 1.0, 2.0, 3.0 }.AsSpan());
        series.AddRange(new List<double> { 4.0, 5.0 });
        Assert.Equal(5, series.Count);
        Assert.Equal(5.0, series[4]);
    }

    // ---------- Clear ----------

    [Fact]
    public void Clear_RemovesAllSamples()
    {
        var series = new FrameGraphSeries();
        series.Add(10.0);
        series.Add(20.0);
        series.Clear();
        Assert.Equal(0, series.Count);
    }
}
