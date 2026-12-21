using System;
using System.Threading;

namespace JellyPulse.Web;

/// <summary>
/// Counters shown by the admin self-check.
/// </summary>
public sealed class InjectionDiagnostics
{
    private long _count;

    /// <summary>Gets the number of patched index.html responses.</summary>
    public long InjectionCount => Interlocked.Read(ref _count);

    /// <summary>Gets the last patch time.</summary>
    public DateTime? LastInjectionUtc { get; private set; }

    /// <summary>Gets the last problem.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets the last time a browser reported the script as running.</summary>
    public DateTime? LastClientPingUtc { get; private set; }

    /// <summary>Gets the version reported by the last browser ping.</summary>
    public string? LastClientVersion { get; private set; }

    /// <summary>Records a successful injection.</summary>
    public void Injected()
    {
        Interlocked.Increment(ref _count);
        LastInjectionUtc = DateTime.UtcNow;
        LastError = null;
    }

    /// <summary>Records an injection problem.</summary>
    /// <param name="error">Message.</param>
    public void Failed(string error) => LastError = error;

    /// <summary>Records a browser ping.</summary>
    /// <param name="version">Client script version.</param>
    public void ClientPing(string? version)
    {
        LastClientPingUtc = DateTime.UtcNow;
        LastClientVersion = version;
    }
}
