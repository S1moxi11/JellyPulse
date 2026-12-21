using System;
using System.Collections.Generic;

namespace JellyPulse.Services;

/// <summary>A title used as the seed of a "Because you loved / watched …" row.</summary>
public sealed class SeedInfo
{
    /// <summary>Gets the seed title.</summary>
    public required ItemFeatures Features { get; init; }

    /// <summary>Gets the signal kind (SuperLike, Like, Favorite or Watched).</summary>
    public required SignalKind Kind { get; init; }

    /// <summary>Gets the signal weight.</summary>
    public double Weight { get; init; }

    /// <summary>Gets the titles most similar to the seed (already filtered).</summary>
    public List<ScoredItem> Similar { get; init; } = new();
}

/// <summary>
/// Everything computed for one user; cached and recomposed cheaply for filters / reshuffles.
/// </summary>
public sealed class UserModel
{
    /// <summary>Gets the owner.</summary>
    public required Guid UserId { get; init; }

    /// <summary>Gets when it was computed.</summary>
    public DateTime ComputedUtc { get; init; } = DateTime.UtcNow;

    /// <summary>Gets the computation time in milliseconds.</summary>
    public long ElapsedMs { get; set; }

    /// <summary>Gets a value indicating whether the user has no positive signal.</summary>
    public bool ColdStart { get; init; }

    /// <summary>Gets the ranked, eligible candidates (best first, capped).</summary>
    public List<ScoredItem> Ranked { get; init; } = new();

    /// <summary>Gets the seeds of the "Because…" rows (most relevant first).</summary>
    public List<SeedInfo> Seeds { get; init; } = new();

    /// <summary>Gets the profile weight per lower-cased genre name (for Seerr titles).</summary>
    public Dictionary<string, double> GenreAffinity { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the strongest genres (display names).</summary>
    public List<string> TopGenres { get; init; } = new();

    /// <summary>Gets the TMDb ids present in the library ("movie:1", "tv:2").</summary>
    public HashSet<string> LocalTmdbKeys { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Gets the seeds usable for Seerr discovery (positive signals with a TMDb id).</summary>
    public List<SeedInfo> DiscoverSeeds { get; init; } = new();

    /// <summary>Gets the number of explicit feedbacks.</summary>
    public int FeedbackCount { get; init; }
}
