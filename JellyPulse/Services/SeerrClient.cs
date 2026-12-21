using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace JellyPulse.Services;

/// <summary>A title returned by Seerr (TMDb data + local availability).</summary>
public sealed class SeerrTitle
{
    /// <summary>Gets or sets the TMDb id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets "movie" or "tv".</summary>
    [JsonPropertyName("mediaType")]
    public string? MediaType { get; set; }

    /// <summary>Gets or sets the movie title.</summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>Gets or sets the show name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the movie release date.</summary>
    [JsonPropertyName("releaseDate")]
    public string? ReleaseDate { get; set; }

    /// <summary>Gets or sets the show first air date.</summary>
    [JsonPropertyName("firstAirDate")]
    public string? FirstAirDate { get; set; }

    /// <summary>Gets or sets the TMDb poster path.</summary>
    [JsonPropertyName("posterPath")]
    public string? PosterPath { get; set; }

    /// <summary>Gets or sets the overview.</summary>
    [JsonPropertyName("overview")]
    public string? Overview { get; set; }

    /// <summary>Gets or sets the TMDb vote average.</summary>
    [JsonPropertyName("voteAverage")]
    public double? VoteAverage { get; set; }

    /// <summary>Gets or sets the TMDb vote count.</summary>
    [JsonPropertyName("voteCount")]
    public int? VoteCount { get; set; }

    /// <summary>Gets or sets the TMDb genre ids.</summary>
    [JsonPropertyName("genreIds")]
    public int[]? GenreIds { get; set; }

    /// <summary>Gets or sets the Seerr media info (null when Seerr never saw the title).</summary>
    [JsonPropertyName("mediaInfo")]
    public SeerrMediaInfo? MediaInfo { get; set; }

    /// <summary>Gets the display title.</summary>
    [JsonIgnore]
    public string DisplayName => Title ?? Name ?? string.Empty;

    /// <summary>Gets the year.</summary>
    [JsonIgnore]
    public int? Year
    {
        get
        {
            var d = ReleaseDate ?? FirstAirDate;
            return d is { Length: >= 4 } && int.TryParse(d.AsSpan(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ? y : null;
        }
    }
}

/// <summary>Seerr media info.</summary>
public sealed class SeerrMediaInfo
{
    /// <summary>Gets or sets the status: 1 unknown, 2 pending, 3 processing, 4 partially available, 5 available, 6 blocklisted/deleted.</summary>
    [JsonPropertyName("status")]
    public int Status { get; set; }
}

/// <summary>Result of a request call.</summary>
/// <param name="Success">True when Seerr accepted the request.</param>
/// <param name="StatusCode">HTTP status.</param>
/// <param name="Message">Error message from Seerr, if any.</param>
public sealed record SeerrRequestResult(bool Success, int StatusCode, string? Message);

/// <summary>
/// Minimal Jellyseerr / Overseerr API v1 client. The API key never leaves the server.
/// </summary>
public sealed class SeerrClient
{
    private static readonly TimeSpan TitleCacheDuration = TimeSpan.FromHours(12);
    private static readonly TimeSpan UserCacheDuration = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SeerrClient> _logger;
    private readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<SeerrTitle> Titles)> _recommendationCache = new(StringComparer.Ordinal);
    private (DateTime At, string Key, List<SeerrUser> Users)? _users;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger.</param>
    public SeerrClient(IHttpClientFactory httpClientFactory, ILogger<SeerrClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>Gets a value indicating whether Seerr is configured.</summary>
    public static bool IsConfigured => Plugin.Instance?.Configuration.IsSeerrConfigured == true;

    /// <summary>Drops cached Seerr responses.</summary>
    public void ClearCache()
    {
        _recommendationCache.Clear();
        _users = null;
    }

    /// <summary>Checks URL + key: calls /api/v1/status (public) then /api/v1/auth/me (needs a valid key).</summary>
    /// <param name="url">Base URL.</param>
    /// <param name="apiKey">API key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>(ok, message).</returns>
    public async Task<(bool Ok, string Message)> TestAsync(string url, string apiKey, CancellationToken cancellationToken)
    {
        try
        {
            using var status = await SendAsync(HttpMethod.Get, url, apiKey, "status", null, cancellationToken).ConfigureAwait(false);
            if (!status.IsSuccessStatusCode)
            {
                return (false, $"Seerr unreachable: HTTP {(int)status.StatusCode} on /api/v1/status");
            }

            var statusJson = await status.Content.ReadFromJsonAsync<JsonElement>(JsonOptions, cancellationToken).ConfigureAwait(false);
            var version = statusJson.TryGetProperty("version", out var v) ? v.GetString() : "?";

            using var me = await SendAsync(HttpMethod.Get, url, apiKey, "auth/me", null, cancellationToken).ConfigureAwait(false);
            if (me.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (false, $"Seerr {version} reached, but the API key was refused (HTTP {(int)me.StatusCode}).");
            }

            if (!me.IsSuccessStatusCode)
            {
                return (false, $"Seerr {version} reached, /api/v1/auth/me answered HTTP {(int)me.StatusCode}.");
            }

            return (true, $"Connected to Seerr {version}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException)
        {
            return (false, "Connection failed: " + ex.Message);
        }
    }

    /// <summary>TMDb recommendations for a title, via Seerr (cached 12 h).</summary>
    /// <param name="mediaType">movie / tv.</param>
    /// <param name="tmdbId">TMDb id.</param>
    /// <param name="language">ISO language, e.g. "fr".</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Titles (empty on error).</returns>
    public async Task<IReadOnlyList<SeerrTitle>> GetRecommendationsAsync(string mediaType, int tmdbId, string? language, CancellationToken cancellationToken)
    {
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is null || !cfg.IsSeerrConfigured)
        {
            return Array.Empty<SeerrTitle>();
        }

        var lang = string.IsNullOrWhiteSpace(language) ? "en" : language;
        var key = $"{mediaType}:{tmdbId}:{lang}";
        if (_recommendationCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < TitleCacheDuration)
        {
            return cached.Titles;
        }

        var titles = new List<SeerrTitle>();
        foreach (var kind in new[] { "recommendations", "similar" })
        {
            try
            {
                using var response = await SendAsync(HttpMethod.Get, cfg.SeerrUrl, cfg.SeerrApiKey, $"{mediaType}/{tmdbId}/{kind}?page=1&language={Uri.EscapeDataString(lang)}", null, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogDebug("JellyPulse: Seerr {Kind} for {Type}/{Id} → HTTP {Code}", kind, mediaType, tmdbId, (int)response.StatusCode);
                    continue;
                }

                var page = await response.Content.ReadFromJsonAsync<SeerrPage<SeerrTitle>>(JsonOptions, cancellationToken).ConfigureAwait(false);
                foreach (var t in page?.Results ?? new List<SeerrTitle>())
                {
                    t.MediaType ??= mediaType;
                    if (!titles.Any(x => x.Id == t.Id && x.MediaType == t.MediaType))
                    {
                        titles.Add(t);
                    }
                }

                // "recommendations" is usually enough; "similar" only fills thin results.
                if (titles.Count >= 12)
                {
                    break;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning("JellyPulse: Seerr call failed for {Type}/{Id}: {Message}", mediaType, tmdbId, ex.Message);
            }
        }

        _recommendationCache[key] = (DateTime.UtcNow, titles);
        return titles;
    }

    /// <summary>Creates a request in Seerr.</summary>
    /// <param name="mediaType">movie / tv.</param>
    /// <param name="tmdbId">TMDb id.</param>
    /// <param name="jellyfinUserId">Jellyfin user (to attribute the request).</param>
    /// <param name="jellyfinUserName">Jellyfin user name (fallback matching).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result.</returns>
    public async Task<SeerrRequestResult> RequestAsync(string mediaType, int tmdbId, Guid jellyfinUserId, string jellyfinUserName, CancellationToken cancellationToken)
    {
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is null || !cfg.IsSeerrConfigured)
        {
            return new SeerrRequestResult(false, 503, "Seerr is not configured.");
        }

        var body = new Dictionary<string, object> { ["mediaType"] = mediaType, ["mediaId"] = tmdbId };
        if (mediaType == "tv")
        {
            body["seasons"] = "all";
        }

        if (cfg.SeerrRequestAsUser)
        {
            var seerrUserId = await FindSeerrUserAsync(jellyfinUserId, jellyfinUserName, cancellationToken).ConfigureAwait(false);
            if (seerrUserId is not null)
            {
                body["userId"] = seerrUserId.Value;
            }
        }

        try
        {
            using var response = await SendAsync(HttpMethod.Post, cfg.SeerrUrl, cfg.SeerrApiKey, "request", body, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                _recommendationCache.Clear(); // statuses changed
                return new SeerrRequestResult(true, (int)response.StatusCode, null);
            }

            string? message = null;
            try
            {
                var err = await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions, cancellationToken).ConfigureAwait(false);
                message = err.TryGetProperty("message", out var m) ? m.GetString() : null;
            }
            catch (JsonException)
            {
            }

            return new SeerrRequestResult(false, (int)response.StatusCode, message ?? response.ReasonPhrase);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new SeerrRequestResult(false, 502, ex.Message);
        }
    }

    private async Task<int?> FindSeerrUserAsync(Guid jellyfinUserId, string jellyfinUserName, CancellationToken cancellationToken)
    {
        var cfg = Plugin.Instance!.Configuration;
        var cacheKey = cfg.SeerrUrl + "|" + cfg.SeerrApiKey;
        if (_users is not { } u || u.Key != cacheKey || DateTime.UtcNow - u.At > UserCacheDuration)
        {
            var users = new List<SeerrUser>();
            try
            {
                for (var skip = 0; skip < 5000; skip += 100)
                {
                    using var response = await SendAsync(HttpMethod.Get, cfg.SeerrUrl, cfg.SeerrApiKey, $"user?take=100&skip={skip}", null, cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        break;
                    }

                    var page = await response.Content.ReadFromJsonAsync<SeerrPage<SeerrUser>>(JsonOptions, cancellationToken).ConfigureAwait(false);
                    var results = page?.Results ?? new List<SeerrUser>();
                    users.AddRange(results);
                    if (results.Count < 100)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning("JellyPulse: cannot list Seerr users: {Message}", ex.Message);
            }

            _users = (DateTime.UtcNow, cacheKey, users);
        }

        var list = _users!.Value.Users;
        var match = list.FirstOrDefault(x => Guid.TryParse(x.JellyfinUserId, out var g) && g.Equals(jellyfinUserId))
                    ?? list.FirstOrDefault(x => string.Equals(x.JellyfinUsername, jellyfinUserName, StringComparison.OrdinalIgnoreCase))
                    ?? list.FirstOrDefault(x => string.Equals(x.Username, jellyfinUserName, StringComparison.OrdinalIgnoreCase));
        return match?.Id;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string baseUrl, string apiKey, string path, object? body, CancellationToken cancellationToken)
    {
        var uri = new Uri(baseUrl.TrimEnd('/') + "/api/v1/" + path);
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Seerr URL must start with http:// or https://");
        }

        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("X-Api-Key", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null)
        {
            // Buffered string content: sends a Content-Length (some reverse proxies reject chunked bodies).
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), System.Text.Encoding.UTF8, "application/json");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        return await client.SendAsync(request, cts.Token).ConfigureAwait(false);
    }

    private sealed class SeerrPage<T>
    {
        [JsonPropertyName("results")]
        public List<T>? Results { get; set; }
    }

    private sealed class SeerrUser
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("jellyfinUserId")]
        public string? JellyfinUserId { get; set; }

        [JsonPropertyName("jellyfinUsername")]
        public string? JellyfinUsername { get; set; }

        [JsonPropertyName("username")]
        public string? Username { get; set; }
    }
}
