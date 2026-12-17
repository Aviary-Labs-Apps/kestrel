namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class ProcessTargetingTests
{
    // ---------- ResolveManualTarget: manual PID -> process name re-match ----------

    private static Dictionary<int, string?> NameMap(params (int Pid, string Name)[] entries)
    {
        var map = new Dictionary<int, string?>();
        foreach (var (pid, name) in entries)
        {
            map[pid] = name;
        }

        return map;
    }

    [Fact]
    public void ResolveManualTarget_SavedPidAliveAndMatchingName_ReturnsSavedPid()
    {
        var map = NameMap((4242, "Game"));
        int? result = FpsMetricProvider.ResolveManualTarget(4242, "Game", map, pid => pid == 4242);
        Assert.Equal(4242, result);
    }

    [Fact]
    public void ResolveManualTarget_SavedPidExited_ReMatchesByProcessName()
    {
        var map = NameMap((4242, "Game"), (9999, "Other"));
        int? result = FpsMetricProvider.ResolveManualTarget(9999, "Game", map, pid => pid == 4242);
        Assert.Equal(4242, result);
    }

    [Fact]
    public void ResolveManualTarget_PidAliveButNameMismatch_ReMatchesByProcessName()
    {
        var map = NameMap((555, "Other"), (777, "Game"));
        int? result = FpsMetricProvider.ResolveManualTarget(555, "Game", map, pid => true);
        Assert.Equal(777, result);
    }

    [Fact]
    public void ResolveManualTarget_NoProcessNameAndPidDead_ReturnsNull()
    {
        var map = NameMap((555, "Game"));
        int? result = FpsMetricProvider.ResolveManualTarget(9999, null, map, pid => pid == 555);
        Assert.Null(result);
    }

    [Fact]
    public void ResolveManualTarget_NoProcessNameAndPidAlive_ReturnsPid()
    {
        var map = NameMap((555, "Game"));
        int? result = FpsMetricProvider.ResolveManualTarget(555, null, map, pid => pid == 555);
        Assert.Equal(555, result);
    }

    // ---------- UWP / ApplicationFrameHost child PID resolution ----------

    [Fact]
    public void ResolveHostedChildPid_FindsCoreWindowChildPid()
    {
        var childWindows = new List<WindowInfo>
        {
            new(1, "Windows.UI.Core.CoreWindow", 555),
            new(2, "ApplicationFrameHostWindow", 4242)
        };

        int? result = FpsMetricProvider.ResolveHostedChildPid("ApplicationFrameHost.exe", childWindows);
        Assert.Equal(555, result);
    }

    [Fact]
    public void ResolveHostedChildPid_NonHostedForeground_ReturnsNull()
    {
        var childWindows = new List<WindowInfo> { new(1, "Windows.UI.Core.CoreWindow", 555) };

        int? result = FpsMetricProvider.ResolveHostedChildPid("game.exe", childWindows);
        Assert.Null(result);
    }

    [Fact]
    public void ResolveHostedChildPid_HostedButNoCoreWindowChild_ReturnsNull()
    {
        var childWindows = new List<WindowInfo> { new(2, "ApplicationFrameHostWindow", 4242) };

        int? result = FpsMetricProvider.ResolveHostedChildPid("ApplicationFrameHost.exe", childWindows);
        Assert.Null(result);
    }

    [Fact]
    public void IsApplicationFrameHostProcess_DetectsHostedProcesses()
    {
        Assert.True(FpsMetricProvider.IsApplicationFrameHostProcess("ApplicationFrameHost.exe"));
        Assert.True(FpsMetricProvider.IsApplicationFrameHostProcess("ApplicationFrameHost"));
        Assert.False(FpsMetricProvider.IsApplicationFrameHostProcess("game.exe"));
        Assert.False(FpsMetricProvider.IsApplicationFrameHostProcess(null));
    }

    // ---------- DXGI-over-DxgKrnl precedence (no double counting) ----------

    private static FrameRateWindow CreateWindowWithFrames(params long[] timestamps)
    {
        var window = new FrameRateWindow();
        foreach (var timestamp in timestamps)
        {
            window.AddFrame(timestamp);
        }

        return window;
    }

    [Fact]
    public void SelectWindowForTarget_PrefersDxgiOverDxgKrnl()
    {
        var dxgiWindow = CreateWindowWithFrames(1000, 2000);
        var dxgkrnlWindow = CreateWindowWithFrames(3000, 4000);

        FrameRateWindow? selected = FpsMetricProvider.SelectWindowForTarget(dxgiWindow, dxgkrnlWindow);
        Assert.Same(dxgiWindow, selected);
    }

    [Fact]
    public void SelectWindowForTarget_FallsBackToDxgKrnlOnlyWhenNoDxgiSamples()
    {
        var dxgiWindow = new FrameRateWindow();
        var dxgkrnlWindow = CreateWindowWithFrames(3000, 4000);

        FrameRateWindow? selected = FpsMetricProvider.SelectWindowForTarget(dxgiWindow, dxgkrnlWindow);
        Assert.Same(dxgkrnlWindow, selected);
    }

    [Fact]
    public void SelectWindowForTarget_ReturnsNullWhenNeitherHasFrames()
    {
        var dxgiWindow = new FrameRateWindow();
        var dxgkrnlWindow = new FrameRateWindow();

        FrameRateWindow? selected = FpsMetricProvider.SelectWindowForTarget(dxgiWindow, dxgkrnlWindow);
        Assert.Null(selected);
    }

    // ---------- AppSettings process name persistence ----------

    [Fact]
    public void AppSettings_ManualTargetProcessName_PersistsAndResets()
    {
        var settings = AppSettings.CreateDefault();
        Assert.Null(settings.ManualTargetProcessName);

        settings.ManualTargetPid = 4242;
        settings.ManualTargetProcessName = "Game.exe";
        Assert.Equal("Game.exe", settings.ManualTargetProcessName);

        settings.ResetToDefaults();
        Assert.Null(settings.ManualTargetPid);
        Assert.Null(settings.ManualTargetProcessName);
    }
}
