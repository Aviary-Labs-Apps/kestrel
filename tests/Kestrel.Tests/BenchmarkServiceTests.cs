namespace Kestrel.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kestrel.Services;
using Xunit;

public sealed class BenchmarkServiceTests
{
    private static string TempDir()
    {
        return Path.Combine(Path.GetTempPath(), "kestrel_bench_" + Guid.NewGuid().ToString("N"));
    }

    private static void AssertAlmost(double expected, double actual)
    {
        double tolerance = 1e-6 * Math.Max(1.0, Math.Abs(expected));
        Assert.True(Math.Abs(expected - actual) <= tolerance,
            $"expected {expected}, actual {actual}");
    }

    // ---------- RecordFrameDelta / capture state ----------

    [Fact]
    public async Task RecordFrameDelta_WithoutCapture_IsIgnored()
    {
        var service = new BenchmarkService(TempDir());
        service.RecordFrameDelta(16.0);
        Assert.False(service.IsCapturing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StopCaptureAndExportAsync());
    }

    [Fact]
    public void StartCapture_Twice_Throws()
    {
        var service = new BenchmarkService(TempDir());
        service.StartCapture(null);
        Assert.Throws<InvalidOperationException>(() => service.StartCapture(null));
    }

    [Fact]
    public async Task RecordFrameDelta_AfterStop_IsIgnored()
    {
        var service = new BenchmarkService(TempDir());
        service.StartCapture(null);
        service.RecordFrameDelta(16.0);
        await service.StopCaptureAndExportAsync();
        service.RecordFrameDelta(33.0);
        Assert.False(service.IsCapturing);
    }

    [Fact]
    public async Task RecordFrameDelta_FromMultipleThreads_IsThreadSafe()
    {
        var service = new BenchmarkService(TempDir());
        service.StartCapture(null);
        var barrier = new TaskCompletionSource();
        var threads = Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 25; i++)
                {
                    service.RecordFrameDelta(16.0);
                }

                barrier.SetResult();
            }))
            .ToList();
        await barrier.Task;
        await service.StopCaptureAndExportAsync();

        var summary = service.LastSummary;
        Assert.NotNull(summary);
        Assert.Equal(100, summary!.FrameCount);
    }

    // ---------- Exports ----------

    [Fact]
    public async Task CaptureWithFrames_ExportsCsvAndSummary()
    {
        var outputDirectory = TempDir();
        var service = new BenchmarkService(outputDirectory);
        service.StartCapture("game");
        service.RecordFrameDelta(16.667);
        service.RecordFrameDelta(33.333);
        service.RecordFrameDelta(50.0);
        var summary = await service.StopCaptureAndExportAsync();

        Assert.Equal(3, summary.FrameCount);
        Assert.Equal("game", summary.TargetName);

        double[] times = { 16.667, 33.333, 50.0 };
        AssertAlmost(summary.AverageFps, BenchmarkService.AverageFps(times));
        AssertAlmost(summary.MaxFps, BenchmarkService.MaxFps(times));
        AssertAlmost(summary.OnePercentLowFps, BenchmarkService.OnePercentLowFps(times));
        AssertAlmost(summary.PointOnePercentLowFps, BenchmarkService.PointOnePercentLowFps(times));
        Assert.True(summary.DurationSeconds >= 0);

        var files = Directory.GetFiles(outputDirectory);
        Assert.Contains(files, f => f.EndsWith(".csv"));
        Assert.Contains(files, f => f.EndsWith(".txt"));

        var csvLines = File.ReadAllLines(files.First(f => f.EndsWith(".csv")));
        Assert.Equal("FrameIndex,FrameTimeMs,InstantFps", csvLines[0]);
        Assert.True(csvLines.Length == 4); // header + 3 rows
        Assert.StartsWith("0,16.667,", csvLines[1]);
        Assert.StartsWith("1,33.333,", csvLines[2]);
        Assert.StartsWith("2,50,", csvLines[3]);

        var txt = File.ReadAllText(files.First(f => f.EndsWith(".txt")));
        Assert.Contains("FrameCount: 3", txt);
        Assert.Contains("Target: game", txt);
    }

    [Fact]
    public async Task EmptyCapture_ExportsZeroFrames()
    {
        var outputDirectory = TempDir();
        var service = new BenchmarkService(outputDirectory);
        service.StartCapture(null);
        var summary = await service.StopCaptureAndExportAsync();

        Assert.Equal(0, summary.FrameCount);
        Assert.Equal(0d, summary.AverageFps);
        Assert.Equal(0d, summary.MaxFps);
        Assert.Equal(0d, summary.OnePercentLowFps);
        Assert.Equal(0d, summary.PointOnePercentLowFps);

        var csvLines = File.ReadAllLines(Directory.GetFiles(outputDirectory).First(f => f.EndsWith(".csv")));
        Assert.True(csvLines.Length == 1);
        Assert.Equal("FrameIndex,FrameTimeMs,InstantFps", csvLines[0]);

        var txt = File.ReadAllText(Directory.GetFiles(outputDirectory).First(f => f.EndsWith(".txt")));
        Assert.Contains("FrameCount: 0", txt);
    }

    [Fact]
    public async Task StopCaptureAndExportAsync_WithoutCapture_Throws()
    {
        var service = new BenchmarkService(TempDir());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StopCaptureAndExportAsync());
    }

    // ---------- Summary percentile math ----------

    [Fact]
    public void AverageFps_Computes1000OverMeanFrameTime()
    {
        double[] times = { 10.0, 20.0, 30.0 };
        AssertAlmost(BenchmarkService.AverageFps(times), 1000.0 / ((10.0 + 20.0 + 30.0) / 3.0));
    }

    [Fact]
    public void MaxFps_Is1000OverMinimumFrameTime()
    {
        double[] times = { 10.0, 20.0, 30.0 };
        Assert.Equal(100.0, BenchmarkService.MaxFps(times));
    }

    [Fact]
    public void OnePercentLowFps_ForN200_IsFPSOf199thLargestFrameTime()
    {
        // index = 200 - ceil(0.01 * 200) = 198 -> sorted[198] = 199 ms
        double[] times = Enumerable.Range(1, 200).Select(i => (double)i).ToArray();
        AssertAlmost(BenchmarkService.OnePercentLowFps(times), 1000.0 / 199.0);
    }

    [Fact]
    public void PointOnePercentLowFps_ForN200_IsFPSOfLargestFrameTime()
    {
        // index = 200 - ceil(0.001 * 200) = 199 -> sorted[199] = 200 ms
        double[] times = Enumerable.Range(1, 200).Select(i => (double)i).ToArray();
        AssertAlmost(BenchmarkService.PointOnePercentLowFps(times), 5.0);
    }

    [Fact]
    public void LowFps_Empty_ReturnsZero()
    {
        Assert.Equal(0d, BenchmarkService.OnePercentLowFps(Array.Empty<double>()));
        Assert.Equal(0d, BenchmarkService.PointOnePercentLowFps(Array.Empty<double>()));
        Assert.Equal(0d, BenchmarkService.AverageFps(Array.Empty<double>()));
        Assert.Equal(0d, BenchmarkService.MaxFps(Array.Empty<double>()));
    }
}
