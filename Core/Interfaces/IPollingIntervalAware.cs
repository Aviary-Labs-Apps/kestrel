namespace Kestrel.Core.Interfaces;

/// <summary>
/// Implemented by metric providers that support a configurable polling interval.
/// </summary>
public interface IPollingIntervalAware
{
    /// <summary>
    /// Sets the polling interval (in milliseconds) used by the provider.
    /// </summary>
    void SetPollingInterval(int pollIntervalMs);
}
