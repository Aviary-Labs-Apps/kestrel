namespace Kestrel.Tests;

using System.Reflection;
using System.Runtime.InteropServices;
using Kestrel.Core.Models;
using Kestrel.Interop;
using Kestrel.Metrics;
using Kestrel.ViewModels;
using Xunit;

public sealed class MemoryMetricProvidersTests
{
    private const ulong Gb = 1024UL * 1024 * 1024;

    // ---------- RAM provider metadata ----------

    [Fact]
    public void RamProvider_Metadata_MatchSpec()
    {
        var provider = new SystemRamMetricProvider();

        Assert.Equal(MetricIds.MemRam, provider.Id);
        Assert.Equal("RAM", provider.DisplayName);
        Assert.Equal("GB", provider.Unit);
    }

    // ---------- Byte-to-GB conversion (used = total - avail) ----------

    [Theory]
    [InlineData(8 * Gb, 2 * Gb, 6.0)]
    [InlineData(4 * Gb, 0, 4.0)]
    [InlineData(1 * Gb, 0, 1.0)]
    [InlineData(0, 0, 0.0)]
    [InlineData(100, 200, 0.0)] // invalid: avail > total
    public void RamProvider_Conversion_UsesTotalMinusAvail(ulong total, ulong avail, double expected)
    {
        var provider = new SystemRamMetricProvider(() => (total, avail));
        provider.IsEnabled = true;

        Assert.Equal(expected, provider.GetCurrentValue(), 5);
    }

    // ---------- Invalid / zero total memory fallback (0) ----------

    [Fact]
    public void RamProvider_ZeroTotal_ReturnsZero()
    {
        var provider = new SystemRamMetricProvider(() => (0, 0));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    [Fact]
    public void RamProvider_AvailExceedsTotal_ReturnsZero()
    {
        var provider = new SystemRamMetricProvider(() => (100, 200));
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- RAM API failure / sample throwing ----------

    [Fact]
    public void RamProvider_SampleThrows_ReturnsZero()
    {
        var provider = new SystemRamMetricProvider(Throw);
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    [Fact]
    public void RamProvider_SampleThrows_ThenRecovers()
    {
        var shouldThrow = true;
        var provider = new SystemRamMetricProvider(() =>
        {
            if (shouldThrow)
            {
                shouldThrow = false;
                throw new InvalidOperationException("sample failure");
            }

            return (8 * Gb, 2 * Gb);
        });
        provider.IsEnabled = true;

        // First call: the sample throws, so the value is 0.
        Assert.Equal(0.0, provider.GetCurrentValue());
        // Second call: the sample works again.
        Assert.Equal(6.0, provider.GetCurrentValue(), 5);
    }

    // ---------- Disabled provider does not sample ----------

    [Fact]
    public void RamProvider_Disabled_DoesNotSample()
    {
        var called = false;
        var provider = new SystemRamMetricProvider(() =>
        {
            called = true;
            return (8 * Gb, 2 * Gb);
        });
        Assert.False(provider.IsEnabled);

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.False(called);
    }

    // ---------- VRAM provider metadata ----------

    [Fact]
    public void VramProvider_Metadata_MatchSpec()
    {
        var provider = new GpuVramMetricProvider();

        Assert.Equal(MetricIds.MemVram, provider.Id);
        Assert.Equal("VRAM", provider.DisplayName);
        Assert.Equal("GB", provider.Unit);
    }

    // ---------- VRAM byte-to-GB conversion ----------

    [Fact]
    public void VramProvider_Sample_ConvertsBytesToGb()
    {
        var provider = new GpuVramMetricProvider(() => 4 * Gb);
        provider.IsEnabled = true;

        Assert.Equal(4.0, provider.GetCurrentValue(), 5);
    }

    [Fact]
    public void VramProvider_NullSample_ReturnsZero()
    {
        var provider = new GpuVramMetricProvider(() => (ulong?)null);
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- VRAM query failure / throws ----------

    [Fact]
    public void VramProvider_SampleThrows_ReturnsZero()
    {
        var provider = new GpuVramMetricProvider(ThrowVram);
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    [Fact]
    public void VramProvider_SampleThrows_ThenRecovers()
    {
        var shouldThrow = true;
        var provider = new GpuVramMetricProvider(() =>
        {
            if (shouldThrow)
            {
                shouldThrow = false;
                throw new InvalidOperationException("sample failure");
            }

            return 4 * Gb;
        });
        provider.IsEnabled = true;

        // First call: the sample throws, so the value is 0.
        Assert.Equal(0.0, provider.GetCurrentValue());
        // Second call: the sample works again.
        Assert.Equal(4.0, provider.GetCurrentValue(), 5);
    }

    // ---------- Disabled provider does not sample ----------

    [Fact]
    public void VramProvider_Disabled_DoesNotSample()
    {
        var called = false;
        var provider = new GpuVramMetricProvider(() =>
        {
            called = true;
            return 4 * Gb;
        });
        Assert.False(provider.IsEnabled);

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.False(called);
    }

    // ---------- MEMORYSTATUSEX layout (64 bytes) ----------

    [Fact]
    public void MemoryStatusStruct_Size_Is64Bytes()
    {
        Assert.Equal(64, Marshal.SizeOf<Win32Native.MEMORYSTATUSEX>());
    }

    // ---------- DxgiQueryVideoMemoryInfo layout (32 bytes) ----------

    [Fact]
    public void DxgiQueryVideoMemoryInfo_Size_Is32Bytes()
    {
        Assert.Equal(32, Marshal.SizeOf<DxgiQueryVideoMemoryInfo>());
    }

    // ---------- Live memory status via GlobalMemoryStatusEx ----------

    [Fact]
    public void Win32Native_GetMemoryStatus_ReturnsValidStatus()
    {
        var status = Win32Native.GetMemoryStatus();
        Assert.NotNull(status);
        Assert.True(status!.Value.ullTotalPhys > 0);
    }

    // ---------- Live DXGI VRAM query: repeated calls must not crash ----------

    [Fact]
    public void Win32Native_GetLocalDedicatedVramUsedBytes_AvailableRepeatedly()
    {
        // The query must be safe to call repeatedly (the polling loop calls it
        // at 250-1000 ms intervals). It returns null on headless/software-only
        // systems, or a plausible non-zero byte count otherwise.
        for (int i = 0; i < 10; i++)
        {
            var result = Win32Native.GetLocalDedicatedVramUsedBytes();
            if (result.HasValue)
            {
                Assert.True(result.Value > 0);
            }
        }
    }

    // ---------- Unit consistency: providers and OverlayViewModel.GetMetricUnit ----------

    [Fact]
    public void MemoryMetricProviders_UnitIsGB_AndOverlayViewModelUnitMatches()
    {
        var ram = new SystemRamMetricProvider();
        var vram = new GpuVramMetricProvider();

        Assert.Equal("GB", ram.Unit);
        Assert.Equal("GB", vram.Unit);

        var method = typeof(OverlayViewModel).GetMethod("GetMetricUnit", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        foreach (string metricId in new[] { MetricIds.MemRam, MetricIds.MemVram })
        {
            var unit = (string?)method!.Invoke(null, new object[] { metricId });
            Assert.Equal("GB", unit);
        }
    }

    private static (ulong TotalPhys, ulong AvailPhys) Throw()
    {
        throw new InvalidOperationException("sample failure");
    }

    private static ulong? ThrowVram()
    {
        throw new InvalidOperationException("sample failure");
    }
}
