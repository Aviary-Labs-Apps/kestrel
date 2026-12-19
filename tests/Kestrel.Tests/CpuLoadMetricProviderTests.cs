namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class CpuLoadMetricProviderTests
{
    private static CpuLoadMetricProvider CreateProvider(params (ulong Idle, ulong Kernel, ulong User)[] samples)
    {
        var queue = new Queue<(ulong, ulong, ulong)>(samples);
        return new CpuLoadMetricProvider(() => queue.Dequeue());
    }

    // ---------- Metadata ----------

    [Fact]
    public void Provider_Metadata_MatchSpec()
    {
        var provider = CreateProvider();

        Assert.Equal(MetricIds.CpuLoad, provider.Id);
        Assert.Equal("CPU", provider.DisplayName);
        Assert.Equal("%", provider.Unit);
    }

    // ---------- First-sample warm-up ----------

    [Fact]
    public void FirstSample_ReturnsZero_InitializesBaseline()
    {
        var provider = CreateProvider((0, 0, 0), (75, 75, 25));
        provider.IsEnabled = true;

        // First sample initializes the baseline and returns 0.
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Steady utilization ----------

    [Theory]
    [InlineData(25, 75, 75, 25)] // idleDelta=75, kernelDelta=75, userDelta=25 -> 25%
    [InlineData(50, 50, 50, 50)] // idleDelta=50, kernelDelta=50, userDelta=50 -> 50%
    [InlineData(100, 0, 100, 0)] // idleDelta=0, kernelDelta=100, userDelta=0 -> 100%
    public void SteadyDeltas_ComputeExpectedLoad(double expected, ulong idleDelta, ulong kernelDelta, ulong userDelta)
    {
        var samples = new List<(ulong, ulong, ulong)>
        {
            (0, 0, 0),
            (idleDelta, kernelDelta, userDelta)
        };
        var provider = CreateProvider(samples.ToArray());
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(expected, provider.GetCurrentValue(), 5);
    }

    // ---------- Zero-delta safety ----------

    [Fact]
    public void ZeroDelta_ReturnsZeroWithoutException()
    {
        var provider = CreateProvider((0, 0, 0), (0, 0, 0));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Wraparound / negative-delta safety ----------

    [Fact]
    public void WraparoundDelta_ReturnsZeroWithoutException()
    {
        var provider = CreateProvider((5000, 5000, 5000), (5, 5, 5));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    [Fact]
    public void NegativeDelta_ReturnsZeroWithoutException()
    {
        var provider = CreateProvider((1000, 2000, 3000), (500, 1500, 2500));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- IsEnabled handling ----------

    [Fact]
    public void DisabledProvider_DoesNotSample()
    {
        var provider = CreateProvider((0, 0, 0));
        Assert.False(provider.IsEnabled);

        // GetCurrentValue must not invoke the sampler while disabled.
        Assert.Equal(0.0, provider.GetCurrentValue());

        provider.IsEnabled = true;
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Stop() resets baseline ----------

    [Fact]
    public void Stop_ResetsBaseline()
    {
        var provider = CreateProvider((0, 0, 0), (75, 75, 25));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        provider.Stop();

        // After Stop, the next sample initializes a new baseline and returns 0.
        Assert.Equal(0.0, provider.GetCurrentValue());
    }
}

/// <summary>
/// KES-3 regression tests for the Win32Native.GetSystemTimes P/Invoke
/// (FileTime layout + live call) and for the CPU load provider's
/// default sampling delegate.
/// </summary>
public sealed class CpuLoadMetricProviderInteropTests
{
    [Fact]
    public void GetSystemTimes_LiveCall_SucceedsWithoutThrowing()
    {
        // Regression: the GetSystemTimes P/Invoke previously had a wrong
        // EntryPoint (EntryPointNotFoundException) and a malformed
        // FileTime, so every call threw.
        var (idle, kernel, user) = Kestrel.Interop.Win32Native.GetSystemTimes();
        Assert.True(idle > 0, "idle ticks since 1601 should be positive");
        Assert.True(kernel > 0, "kernel ticks since 1601 should be positive");
        Assert.True(user > 0, "user ticks since 1601 should be positive");
    }

    [Fact]
    public void FileTime_MarshalSize_Is8Bytes()
    {
        // FILETIME is two 32-bit DWORDs (8 bytes total).
        Assert.Equal(8, System.Runtime.InteropServices.Marshal.SizeOf<Kestrel.Interop.Win32Native.FileTime>());
    }

    [Fact]
    public void DefaultSamplingDelegate_DoesNotThrow()
    {
        // The default sampling delegate is Win32Native.GetSystemTimes;
        // the first sample initializes the baseline without throwing.
        var provider = new CpuLoadMetricProvider();
        provider.IsEnabled = true;
        Assert.Equal(0.0, provider.GetCurrentValue(), 5);
    }
}
