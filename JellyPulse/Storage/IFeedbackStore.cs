using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JellyPulse.Models;

namespace JellyPulse.Storage;

/// <summary>
/// Persists per-user feedback. Implementations must be thread-safe.
/// </summary>
public interface IFeedbackStore
{
    /// <summary>Raised after a user's feedback changed (used to invalidate caches).</summary>
    event EventHandler<Guid>? FeedbackChanged;

    /// <summary>Gets a snapshot (copy) of the user's document.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The document (empty if the user never gave feedback).</returns>
    Task<UserFeedbackDocument> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Sets (or clears with <see cref="FeedbackType.None"/>) the feedback on a library item.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="entry">Entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SetAsync(Guid userId, FeedbackEntry entry, CancellationToken cancellationToken);

    /// <summary>Sets (or clears) the feedback on an external (TMDb) title.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="entry">Entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SetExternalAsync(Guid userId, ExternalFeedbackEntry entry, CancellationToken cancellationToken);

    /// <summary>Lists users that have a feedback file.</summary>
    /// <returns>User ids.</returns>
    IReadOnlyList<Guid> GetKnownUsers();

    /// <summary>Deletes all data of a user (user deleted from Jellyfin).</summary>
    /// <param name="userId">User id.</param>
    void Delete(Guid userId);
}
