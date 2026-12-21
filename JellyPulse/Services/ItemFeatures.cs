using System;
using System.Collections.Generic;

namespace JellyPulse.Services;

/// <summary>
/// The content traits of a Movie / Series used by the similarity engine.
/// Immutable snapshot, shared by every user (access rights are applied separately).
/// </summary>
public sealed class ItemFeatures
{
    /// <summary>Gets the Jellyfin item id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets a value indicating whether the item is a Series (otherwise a Movie).</summary>
    public required bool IsSeries { get; init; }

    /// <summary>Gets the display name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the production year.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the community rating (0-10).</summary>
    public float? CommunityRating { get; init; }

    /// <summary>Gets the official (parental) rating.</summary>
    public string? OfficialRating { get; init; }

    /// <summary>Gets a short overview.</summary>
    public string? Overview { get; init; }

    /// <summary>Gets the date the item was added to the library.</summary>
    public DateTime DateCreated { get; init; }

    /// <summary>Gets the TMDb id when known.</summary>
    public int? TmdbId { get; init; }

    /// <summary>Gets the primary image cache tag.</summary>
    public string? PrimaryImageTag { get; init; }

    /// <summary>Gets the backdrop image cache tag.</summary>
    public string? BackdropImageTag { get; init; }

    /// <summary>Gets the genres.</summary>
    public IReadOnlyList<string> Genres { get; init; } = Array.Empty<string>();

    /// <summary>Gets the tags / keywords.</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>Gets the studios / networks.</summary>
    public IReadOnlyList<string> Studios { get; init; } = Array.Empty<string>();

    /// <summary>Gets the directors.</summary>
    public IReadOnlyList<string> Directors { get; init; } = Array.Empty<string>();

    /// <summary>Gets the writers / creators.</summary>
    public IReadOnlyList<string> Writers { get; init; } = Array.Empty<string>();

    /// <summary>Gets the top billed actors.</summary>
    public IReadOnlyList<string> Actors { get; init; } = Array.Empty<string>();
}

/// <summary>
/// The category of a trait; also used as the prefix of feature keys ("g:drama").
/// </summary>
public enum FeatureKind
{
    /// <summary>Genre.</summary>
    Genre,

    /// <summary>Tag / keyword.</summary>
    Tag,

    /// <summary>Studio / network.</summary>
    Studio,

    /// <summary>Director.</summary>
    Director,

    /// <summary>Writer / creator.</summary>
    Writer,

    /// <summary>Actor.</summary>
    Actor
}
