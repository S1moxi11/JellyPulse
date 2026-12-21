using System;
using System.Collections.Generic;
using JellyPulse.Models;

namespace JellyPulse.Api.Models;

/// <summary>A card of the For You page.</summary>
public sealed class RecommendationItemDto
{
    /// <summary>Gets or sets the Jellyfin item id ("N" format) — null for Seerr titles.</summary>
    public string? Id { get; set; }

    /// <summary>Gets or sets "local" (in the library) or "seerr" (to discover / request).</summary>
    public string Source { get; set; } = "local";

    /// <summary>Gets or sets "Movie" or "Series".</summary>
    public string Type { get; set; } = "Movie";

    /// <summary>Gets or sets the title.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the community rating (0-10).</summary>
    public double? CommunityRating { get; set; }

    /// <summary>Gets or sets the parental rating.</summary>
    public string? OfficialRating { get; set; }

    /// <summary>Gets or sets the overview.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the primary image tag (local).</summary>
    public string? PrimaryImageTag { get; set; }

    /// <summary>Gets or sets the backdrop image tag (local).</summary>
    public string? BackdropImageTag { get; set; }

    /// <summary>Gets or sets the absolute poster URL (Seerr / TMDb).</summary>
    public string? ImageUrl { get; set; }

    /// <summary>Gets or sets the match percentage (1-99).</summary>
    public int Match { get; set; }

    /// <summary>Gets or sets the reasons, e.g. [{kind:"Genre", value:"Thriller"}].</summary>
    public List<ReasonDto> Reasons { get; set; } = new();

    /// <summary>Gets or sets the user's current feedback.</summary>
    public FeedbackType Feedback { get; set; }

    /// <summary>Gets or sets the TMDb id.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets "movie" / "tv" (Seerr titles).</summary>
    public string? MediaType { get; set; }

    /// <summary>Gets or sets the Seerr status: none, pending, processing, partial, available.</summary>
    public string? RequestStatus { get; set; }
}

/// <summary>A reason (shared trait).</summary>
/// <param name="Kind">Genre, Tag, Studio, Director, Writer, Actor.</param>
/// <param name="Value">Display value.</param>
public sealed record ReasonDto(string Kind, string Value);

/// <summary>A row of the page.</summary>
public sealed class RecommendationSectionDto
{
    /// <summary>Gets or sets a stable id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the kind: recommended, popular, because, discover, discoverBecause.</summary>
    public string Kind { get; set; } = "recommended";

    /// <summary>Gets or sets the seed title ("Because you loved …").</summary>
    public string? SeedName { get; set; }

    /// <summary>Gets or sets the seed item id.</summary>
    public string? SeedId { get; set; }

    /// <summary>Gets or sets a value indicating whether the seed is a SuperLike.</summary>
    public bool SeedSuperLike { get; set; }

    /// <summary>Gets or sets the cards.</summary>
    public List<RecommendationItemDto> Items { get; set; } = new();
}

/// <summary>Response of GET /JellyPulse/Recommendations.</summary>
public sealed class RecommendationsResponseDto
{
    /// <summary>Gets or sets when the underlying model was computed.</summary>
    public DateTime GeneratedUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether the user has no signal yet (popular titles shown).</summary>
    public bool ColdStart { get; set; }

    /// <summary>Gets or sets a value indicating whether Seerr discovery is available.</summary>
    public bool SeerrEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether this user may request titles.</summary>
    public bool CanRequest { get; set; }

    /// <summary>Gets or sets the strongest genres of the taste profile.</summary>
    public List<string> TopGenres { get; set; } = new();

    /// <summary>Gets or sets the number of explicit feedbacks.</summary>
    public int FeedbackCount { get; set; }

    /// <summary>Gets or sets the shuffle seed used.</summary>
    public int Seed { get; set; }

    /// <summary>Gets or sets the rows.</summary>
    public List<RecommendationSectionDto> Sections { get; set; } = new();
}

/// <summary>Body of POST /JellyPulse/Feedback.</summary>
public sealed class FeedbackRequestDto
{
    /// <summary>Gets or sets the Jellyfin item id (library title).</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the TMDb id (Seerr title).</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets "movie" / "tv" (Seerr title).</summary>
    public string? MediaType { get; set; }

    /// <summary>Gets or sets the title name (Seerr title, informative).</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the feedback (None clears it).</summary>
    public FeedbackType Type { get; set; }
}

/// <summary>Feedback state of one item.</summary>
public sealed class FeedbackStateDto
{
    /// <summary>Gets or sets the item id.</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>Gets or sets the explicit feedback.</summary>
    public FeedbackType Type { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is a native favorite that counts as Like.</summary>
    public bool FromFavorite { get; set; }

    /// <summary>Gets or sets a value indicating whether the item can be rated (Movie / Series).</summary>
    public bool Eligible { get; set; }

    /// <summary>Gets or sets the item type.</summary>
    public string? ItemType { get; set; }
}

/// <summary>Body of POST /JellyPulse/Request.</summary>
public sealed class SeerrRequestDto
{
    /// <summary>Gets or sets the TMDb id.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets "movie" or "tv".</summary>
    public string MediaType { get; set; } = "movie";
}

/// <summary>Body of POST /JellyPulse/Seerr/Test.</summary>
public sealed class SeerrTestDto
{
    /// <summary>Gets or sets the URL to test (empty = saved one).</summary>
    public string? Url { get; set; }

    /// <summary>Gets or sets the API key to test (empty = saved one).</summary>
    public string? ApiKey { get; set; }
}

/// <summary>Settings the web client needs (no secret inside).</summary>
public sealed class ClientConfigDto
{
    /// <summary>Gets or sets the plugin version.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether Seerr discovery is on.</summary>
    public bool SeerrEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the user may request.</summary>
    public bool CanRequest { get; set; }

    /// <summary>Gets or sets a value indicating whether detail buttons are shown.</summary>
    public bool ShowDetailButtons { get; set; }

    /// <summary>Gets or sets a value indicating whether context menu entries are shown.</summary>
    public bool ShowContextMenuEntries { get; set; }

    /// <summary>Gets or sets a value indicating whether the end of playback prompt is shown.</summary>
    public bool ShowEndOfPlaybackPrompt { get; set; }

    /// <summary>Gets or sets a value indicating whether favorites count as likes.</summary>
    public bool SyncFavoritesAsLikes { get; set; }

    /// <summary>Gets or sets the custom navigation label.</summary>
    public string? NavigationLabel { get; set; }
}

/// <summary>Self-check report for the admin page.</summary>
public sealed class DiagnosticsDto
{
    /// <summary>Gets or sets the plugin version.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether injection is enabled.</summary>
    public bool ScriptInjectionEnabled { get; set; }

    /// <summary>Gets or sets how many times index.html was patched since start.</summary>
    public long InjectionCount { get; set; }

    /// <summary>Gets or sets the last patch time.</summary>
    public DateTime? LastInjectionUtc { get; set; }

    /// <summary>Gets or sets the last injection problem, if any.</summary>
    public string? LastInjectionError { get; set; }

    /// <summary>Gets or sets the last time a browser reported the script as running.</summary>
    public DateTime? LastClientPingUtc { get; set; }

    /// <summary>Gets or sets the client version of the last ping.</summary>
    public string? LastClientVersion { get; set; }

    /// <summary>Gets or sets the data folder.</summary>
    public string DataPath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the data folder is writable.</summary>
    public bool DataPathWritable { get; set; }

    /// <summary>Gets or sets the number of users that already gave feedback.</summary>
    public int UsersWithFeedback { get; set; }

    /// <summary>Gets or sets the number of cached recommendation sets.</summary>
    public int CachedModels { get; set; }

    /// <summary>Gets or sets the number of cached item feature entries.</summary>
    public int CachedItemFeatures { get; set; }

    /// <summary>Gets or sets a value indicating whether Seerr is configured.</summary>
    public bool SeerrConfigured { get; set; }

    /// <summary>Gets or sets the recommendation computation time for the calling admin (ms).</summary>
    public long? RecommendationTestMs { get; set; }

    /// <summary>Gets or sets the number of rows produced for the calling admin.</summary>
    public int? RecommendationTestSections { get; set; }

    /// <summary>Gets or sets the recommendation test error, if any.</summary>
    public string? RecommendationTestError { get; set; }
}
