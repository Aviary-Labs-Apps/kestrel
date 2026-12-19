namespace Kestrel.Services;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

/// <summary>
/// Summary statistics for a frame-time benchmark capture.
/// </summary>
public sealed record BenchmarkSummary
{
    /// <summary>Number of recorded frame deltas.</summary>
    public int FrameCount { get; init; }

    /// <summary>Capture duration in seconds (wall-clock span from start to stop).</summary>
    public double DurationSeconds { get; init; }

    /// <summary>Average FPS (1000 / average frame time).</summary>
    public double AverageFps { get; init; }

    /// <summary>Max FPS (1000 / minimum frame time).</summary>
    public double MaxFps { get; init; }

    /// <summary>1% low FPS (0.01 fraction of the worst frame times).</summary>
    public double OnePercentLowFps { get; init; }

    /// <summary>0.1% low FPS (0.001 fraction of the worst frame times).</summary>
    public double PointOnePercentLowFps { get; init; }

    /// <summary>The target name captured, or null for auto.</summary>
    public string? TargetName { get; init; }
}

/// <summary>
/// Manages frame-time benchmark captures: frame deltas are buffered via
/// <see cref="RecordFrameDelta"/> (never on the UI dispatcher or ETW consumer
/// thread for writes), and the CSV + summary export happens off the caller
/// thread on capture stop.
/// </summary>
public sealed class BenchmarkService
{
    /// <summary>CSV header line: FrameIndex,FrameTimeMs,InstantFps.</summary>
    public const string CsvHeader = "FrameIndex,FrameTimeMs,InstantFps";

    /// <summary>Default output directory: %AppData%\Kestrel\Benchmarks.</summary>
    public static readonly string DefaultOutputDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Kestrel",
        "Benchmarks");

    private readonly object _lock = new();
    private readonly List<double> _frameTimes = new();
    private bool _isCapturing;
    private string? _targetName;
    private Stopwatch? _captureStopwatch;

    /// <summary>
    /// Gets or sets the output directory for exported benchmark files.
    /// Configurable so tests can redirect to a temp directory.
    /// </summary>
    public string OutputDirectory { get; set; } = DefaultOutputDirectory;

    /// <summary>Gets a value indicating whether a capture is in progress.</summary>
    public bool IsCapturing => _isCapturing;

    /// <summary>Gets the target name of the capture (null for auto).</summary>
    public string? TargetName => _targetName;

    /// <summary>Gets the last completed summary, or null.</summary>
    public BenchmarkSummary? LastSummary { get; private set; }

    /// <summary>
    /// Event raised when a capture finishes and its export completes.
    /// </summary>
    public event Action<BenchmarkSummary>? CaptureCompleted;

    /// <summary>
    /// Initialize the benchmark service with an optional output directory.
    /// </summary>
    /// <param name="outputDirectory">Output directory; defaults to DefaultOutputDirectory.</param>
    public BenchmarkService(string? outputDirectory = null)
    {
        if (outputDirectory is not null)
        {
            OutputDirectory = outputDirectory;
        }
    }

    /// <summary>
    /// Starts a capture. Frame deltas recorded afterwards are buffered until
    /// <see cref="StopCaptureAndExportAsync"/> exports them.
    /// </summary>
    /// <param name="targetName">Optional target name for the capture.</param>
    public void StartCapture(string? targetName)
    {
        lock (_lock)
        {
            if (_isCapturing)
            {
                throw new InvalidOperationException("A benchmark capture is already in progress.");
            }

            _isCapturing = true;
            _targetName = targetName;
            _frameTimes.Clear();
            _captureStopwatch = Stopwatch.StartNew();
        }
    }

    /// <summary>
    /// Records a frame delta (inter-frame time in milliseconds). No-op when no
    /// capture is in progress or the value is not positive.
    /// </summary>
    /// <param name="frameTimeMs">Frame time in milliseconds.</param>
    public void RecordFrameDelta(double frameTimeMs)
    {
        lock (_lock)
        {
            if (!_isCapturing || frameTimeMs <= 0)
            {
                return;
            }

            _frameTimes.Add(frameTimeMs);
        }
    }

    /// <summary>
    /// Stops the capture and exports the buffered frame deltas as CSV + summary
    /// files, off the calling thread. The returned task completes after the
    /// export finishes.
    /// </summary>
    /// <returns>The summary of the exported capture.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no capture is in progress.</exception>
    public async Task<BenchmarkSummary> StopCaptureAndExportAsync()
    {
        List<double> frameTimes;
        string? targetName;
        double durationSeconds;
        lock (_lock)
        {
            if (!_isCapturing)
            {
                throw new InvalidOperationException("No benchmark capture is in progress.");
            }

            _isCapturing = false;
            frameTimes = _frameTimes.ToList();
            targetName = _targetName;
            durationSeconds = (_captureStopwatch ?? Stopwatch.StartNew()).Elapsed.TotalSeconds;
        }

        BenchmarkSummary summary = BuildSummary(frameTimes, targetName, durationSeconds);

        // Export off the caller thread (UI dispatcher / ETW consumer thread).
        await Task.Run(() => WriteExportFiles(OutputDirectory, targetName, frameTimes, summary));

        LastSummary = summary;
        CaptureCompleted?.Invoke(summary);
        return summary;
    }

    /// <summary>Average FPS over the frame times: 1000 / (mean frame time).</summary>
    public static double AverageFps(IReadOnlyList<double> frameTimes)
    {
        if (frameTimes.Count == 0)
        {
            return 0;
        }

        double sum = 0;
        foreach (double frameTimeMs in frameTimes)
        {
            sum += frameTimeMs;
        }

        return 1000.0 / (sum / frameTimes.Count);
    }

    /// <summary>Max FPS: 1000 / minimum frame time.</summary>
    public static double MaxFps(IReadOnlyList<double> frameTimes)
    {
        if (frameTimes.Count == 0)
        {
            return 0;
        }

        double min = double.MaxValue;
        foreach (double frameTimeMs in frameTimes)
        {
            if (frameTimeMs < min)
            {
                min = frameTimeMs;
            }
        }

        return min > 0 ? 1000.0 / min : 0;
    }

    /// <summary>1% low FPS: FPS of the ceil(0.01 * n)-th worst frame time.</summary>
    public static double OnePercentLowFps(IReadOnlyList<double> frameTimes)
    {
        return LowFpsFromPercentile(frameTimes, 0.01);
    }

    /// <summary>0.1% low FPS: FPS of the ceil(0.001 * n)-th worst frame time.</summary>
    public static double PointOnePercentLowFps(IReadOnlyList<double> frameTimes)
    {
        return LowFpsFromPercentile(frameTimes, 0.001);
    }

    /// <summary>
    /// Computes the low FPS for the given percentile fraction by taking the
    /// ceil(fraction * n)-th largest frame time (same convention as
    /// FrameRateWindow.GetFrameTimePercentile) and converting to FPS.
    /// </summary>
    private static double LowFpsFromPercentile(IReadOnlyList<double> frameTimes, double fraction)
    {
        if (frameTimes.Count == 0)
        {
            return 0;
        }

        double[] sorted = frameTimes.ToArray();
        Array.Sort(sorted);

        int count = sorted.Length;
        int index = count - (int)Math.Ceiling(fraction * count);
        if (index < 0)
        {
            index = 0;
        }
        else if (index > count - 1)
        {
            index = count - 1;
        }

        double frameTimeMs = sorted[index];
        if (frameTimeMs <= 0)
        {
            return 0;
        }

        return 1000.0 / frameTimeMs;
    }

    /// <summary>
    /// Builds the summary from the captured frame times and the capture duration.
    /// </summary>
    private static BenchmarkSummary BuildSummary(List<double> frameTimes, string? targetName, double durationSeconds)
    {
        double averageFps = frameTimes.Count > 0 ? AverageFps(frameTimes) : 0;
        double maxFps = frameTimes.Count > 0 ? MaxFps(frameTimes) : 0;
        double onePercentLowFps = frameTimes.Count > 0 ? OnePercentLowFps(frameTimes) : 0;
        double pointOnePercentLowFps = frameTimes.Count > 0 ? PointOnePercentLowFps(frameTimes) : 0;

        return new BenchmarkSummary
        {
            FrameCount = frameTimes.Count,
            DurationSeconds = durationSeconds,
            TargetName = targetName,
            AverageFps = averageFps,
            MaxFps = maxFps,
            OnePercentLowFps = onePercentLowFps,
            PointOnePercentLowFps = pointOnePercentLowFps
        };
    }

    /// <summary>
    /// Writes the CSV (frame rows) and summary text files.
    /// </summary>
    private static void WriteExportFiles(string outputDirectory, string? targetName, List<double> frameTimes, BenchmarkSummary summary)
    {
        Directory.CreateDirectory(outputDirectory);

        string fileBase = $"Benchmark_{SanitizeFileName(targetName ?? "(auto)")}";
        string csvPath = Path.Combine(outputDirectory, fileBase + ".csv");
        string txtPath = Path.Combine(outputDirectory, fileBase + ".txt");

        var csvLines = new List<string> { CsvHeader };
        for (int i = 0; i < frameTimes.Count; i++)
        {
            double frameTimeMs = frameTimes[i];
            double instantFps = 1000.0 / frameTimeMs;
            csvLines.Add($"{i},{Format(frameTimeMs)},{Format(instantFps)}");
        }

        File.WriteAllLines(csvPath, csvLines, new UTF8Encoding(false));

        var summaryLines = new List<string>
        {
            "Benchmark Summary",
            $"Target: {targetName ?? "(auto)"}",
            $"FrameCount: {summary.FrameCount}",
            $"DurationSeconds: {Format(summary.DurationSeconds)}",
            $"AverageFps: {Format(summary.AverageFps)}",
            $"MaxFps: {Format(summary.MaxFps)}",
            $"OnePercentLowFps: {Format(summary.OnePercentLowFps)}",
            $"PointOnePercentLowFps: {Format(summary.PointOnePercentLowFps)}"
        };
        File.WriteAllLines(txtPath, summaryLines, new UTF8Encoding(false));
    }

    /// <summary>Sanitizes a file name fragment.</summary>
    private static string SanitizeFileName(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '.' ? c : '_').ToArray();
        return new string(chars);
    }

    /// <summary>Formats a double with the invariant culture (round-trippable).</summary>
    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
