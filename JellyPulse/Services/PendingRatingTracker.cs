using System;
using System.Collections.Concurrent;

namespace JellyPulse.Services;

/// <summary>
/// Remembers, per user, the last title that was watched to the end (movie, or the show of an episode),
/// so the web client can show a quick "Did you like it?" overlay right after playback.
/// </summary>
public sealed class PendingRatingTracker
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<Guid, (Guid ItemId, DateTime At)> _pending = new();

    /// <summary>Records a finished title.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemId">Movie or Series id.</param>
    public void Record(Guid userId, Guid itemId) => _pending[userId] = (itemId, DateTime.UtcNow);

    /// <summary>Takes (and forgets) the pending title, if recent.</summary>
    /// <param name="userId">User.</param>
    /// <returns>Item id or null.</returns>
    public Guid? Take(Guid userId)
        => _pending.TryRemove(userId, out var p) && DateTime.UtcNow - p.At < MaxAge ? p.ItemId : null;
}
