namespace Kestrel.Core.Models;

/// <summary>
/// Helpers for matching process names against exclusion entries.
/// Matching is case-insensitive and tolerates a missing or present ".exe" suffix.
/// </summary>
public static class ProcessExclusions
{
    /// <summary>
    /// Determines whether the given process name matches any exclusion entry.
    /// Entries and the process name are compared without the ".exe" suffix,
    /// case-insensitively.
    /// </summary>
    /// <param name="processName">The process name (with or without ".exe").</param>
    /// <param name="exclusions">The exclusion entries, or null/empty for none.</param>
    /// <returns>True when the process is excluded.</returns>
    public static bool IsExcluded(string? processName, IReadOnlyList<string>? exclusions)
    {
        if (exclusions is null || exclusions.Count == 0)
            return false;

        if (string.IsNullOrEmpty(processName))
            return false;

        string normalized = NormalizeProcessName(processName);
        foreach (string entry in exclusions)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;

            if (string.Equals(NormalizeProcessName(entry), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Normalizes a process name for comparison: trims whitespace and
    /// removes a trailing ".exe" suffix (case-insensitive).
    /// </summary>
    public static string NormalizeProcessName(string? processName)
    {
        if (string.IsNullOrEmpty(processName))
            return string.Empty;

        string trimmed = processName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return trimmed;
    }
}
