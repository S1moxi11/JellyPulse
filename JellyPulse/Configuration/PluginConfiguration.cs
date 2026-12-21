using MediaBrowser.Model.Plugins;

namespace JellyPulse.Configuration;

/// <summary>
/// Admin settings (Dashboard → Plugins → JellyPulse). Stored by Jellyfin in plugins/configurations/JellyPulse.xml.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    // ---------- Signal weights ----------

    /// <summary>Gets or sets the weight of a SuperLike ("j'adore").</summary>
    public double SuperLikeWeight { get; set; } = 3.0;

    /// <summary>Gets or sets the weight of a Like.</summary>
    public double LikeWeight { get; set; } = 1.5;

    /// <summary>Gets or sets the weight of a watched movie / watched show.</summary>
    public double WatchHistoryWeight { get; set; } = 1.0;

    /// <summary>Gets or sets the weight of a Dislike. Negative: it pushes similar genres/people down.</summary>
    public double DislikeWeight { get; set; } = -1.0;

    /// <summary>Gets or sets the half-life (days) applied to watch history: old views count less.</summary>
    public int WatchHistoryHalfLifeDays { get; set; } = 180;

    // ---------- Feature weights (what makes two titles "similar") ----------

    /// <summary>Gets or sets the weight of genres.</summary>
    public double GenreWeight { get; set; } = 1.0;

    /// <summary>Gets or sets the weight of tags / TMDb keywords.</summary>
    public double TagWeight { get; set; } = 0.6;

    /// <summary>Gets or sets the weight of directors.</summary>
    public double DirectorWeight { get; set; } = 1.0;

    /// <summary>Gets or sets the weight of writers / creators.</summary>
    public double WriterWeight { get; set; } = 0.5;

    /// <summary>Gets or sets the weight of the main cast.</summary>
    public double ActorWeight { get; set; } = 0.5;

    /// <summary>Gets or sets the weight of studios / networks.</summary>
    public double StudioWeight { get; set; } = 0.4;

    /// <summary>Gets or sets how many billed actors are taken into account per title.</summary>
    public int MaxActorsPerItem { get; set; } = 6;

    /// <summary>Gets or sets the share (0-1) of the final score given to community rating.</summary>
    public double QualityBlend { get; set; } = 0.15;

    /// <summary>Gets or sets the amount (0-1) of randomness used by Reshuffle.</summary>
    public double ExplorationFactor { get; set; } = 0.25;

    // ---------- Behaviour ----------

    /// <summary>Gets or sets a value indicating whether native favorites (heart) count as Like (TV/mobile apps).</summary>
    public bool SyncFavoritesAsLikes { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether shows with at least one watched episode are hidden.</summary>
    public bool ExcludeStartedSeries { get; set; } = true;

    /// <summary>Gets or sets the number of items in "Recommended for you".</summary>
    public int RecommendedCount { get; set; } = 30;

    /// <summary>Gets or sets the number of "Because you loved…" rows.</summary>
    public int BecauseYouLovedRows { get; set; } = 2;

    /// <summary>Gets or sets the number of items in each "Because you loved…" row.</summary>
    public int BecauseYouLovedCount { get; set; } = 16;

    /// <summary>Gets or sets how long (minutes) a computed recommendation set stays cached.</summary>
    public int CacheDurationMinutes { get; set; } = 360;

    // ---------- Web client ----------

    /// <summary>Gets or sets a value indicating whether JellyPulse injects its script into the web client index.html (in memory, never on disk).</summary>
    public bool EnableScriptInjection { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Like buttons are added to the item details page.</summary>
    public bool ShowDetailButtons { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Like entries are added to the "..." context menu.</summary>
    public bool ShowContextMenuEntries { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a rating overlay is shown when a movie / episode ends.</summary>
    public bool ShowEndOfPlaybackPrompt { get; set; } = true;

    /// <summary>Gets or sets the label of the navigation entry (empty = translated default).</summary>
    public string NavigationLabel { get; set; } = string.Empty;

    // ---------- Seerr ----------

    /// <summary>Gets or sets the Jellyseerr / Overseerr base URL, e.g. http://seerr:5055.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Seerr API key (Settings → General → API Key). Never sent to browsers.</summary>
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether non-admin users may request titles.</summary>
    public bool SeerrAllowRequests { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether requests are attributed to the matching Seerr user (by Jellyfin id / name).</summary>
    public bool SeerrRequestAsUser { get; set; } = true;

    /// <summary>Gets or sets the number of discovery titles fetched from Seerr.</summary>
    public int SeerrDiscoverCount { get; set; } = 24;

    /// <summary>Gets a value indicating whether Seerr is configured.</summary>
    public bool IsSeerrConfigured => !string.IsNullOrWhiteSpace(SeerrUrl) && !string.IsNullOrWhiteSpace(SeerrApiKey);
}
