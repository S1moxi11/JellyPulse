using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace JellyPulse.Models;

/// <summary>
/// The three explicit states a user can give a title (plus None = no opinion).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FeedbackType>))]
public enum FeedbackType
{
    /// <summary>No opinion (removes the feedback).</summary>
    None = 0,

    /// <summary>"J'aime".</summary>
    Like = 1,

    /// <summary>"J'adore" / double thumbs up: stronger weight.</summary>
    SuperLike = 2,

    /// <summary>"J'aime pas": the title is excluded and its traits are slightly penalised.</summary>
    Dislike = 3
}

/// <summary>
/// Where a feedback entry comes from.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FeedbackSource>))]
public enum FeedbackSource
{
    /// <summary>Explicit click in the web client.</summary>
    Manual = 0,

    /// <summary>Native Jellyfin favorite (heart) mirrored as a Like.</summary>
    Favorite = 1
}

/// <summary>
/// Feedback on a title that exists in the Jellyfin library.
/// </summary>
public class FeedbackEntry
{
    /// <summary>Gets or sets the Jellyfin item id (Movie or Series).</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets the feedback.</summary>
    public FeedbackType Type { get; set; }

    /// <summary>Gets or sets the last update (UTC).</summary>
    public DateTime UpdatedUtc { get; set; }

    /// <summary>Gets or sets a denormalised title name (diagnostics / export only).</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the item kind ("Movie" / "Series").</summary>
    public string? ItemType { get; set; }
}

/// <summary>
/// Feedback on a title that is NOT in the library (Seerr discovery card), keyed by TMDb id.
/// </summary>
public class ExternalFeedbackEntry
{
    /// <summary>Gets or sets the TMDb id.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the media type: "movie" or "tv".</summary>
    public string MediaType { get; set; } = "movie";

    /// <summary>Gets or sets the feedback.</summary>
    public FeedbackType Type { get; set; }

    /// <summary>Gets or sets the last update (UTC).</summary>
    public DateTime UpdatedUtc { get; set; }

    /// <summary>Gets or sets the title (diagnostics only).</summary>
    public string? Name { get; set; }

    /// <summary>Builds the dictionary key for an external title.</summary>
    /// <param name="mediaType">movie / tv.</param>
    /// <param name="tmdbId">TMDb id.</param>
    /// <returns>The key.</returns>
    public static string Key(string mediaType, int tmdbId) => mediaType + ":" + tmdbId;
}

/// <summary>
/// One JSON file per user: data/users/{userId}.json.
/// </summary>
public class UserFeedbackDocument
{
    /// <summary>Gets or sets the schema version (for future migrations).</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the owner.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the feedback on library titles, keyed by item id.</summary>
    public Dictionary<Guid, FeedbackEntry> Items { get; set; } = new();

    /// <summary>Gets or sets the feedback on Seerr / TMDb titles, keyed by "movie:123" / "tv:456".</summary>
    public Dictionary<string, ExternalFeedbackEntry> External { get; set; } = new();
}
