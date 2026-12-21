using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using JellyPulse.Api.Models;
using JellyPulse.Models;
using JellyPulse.Services;
using JellyPulse.Storage;
using JellyPulse.Web;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JellyPulse.Api;

/// <summary>
/// REST API of JellyPulse. Every user-scoped endpoint works on the <b>authenticated</b> user only;
/// reading another user's data requires administrator rights.
/// </summary>
[ApiController]
[Route("JellyPulse")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
public class JellyPulseController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";

    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IFeedbackStore _store;
    private readonly JsonFeedbackStore _jsonStore;
    private readonly RecommendationService _recommendations;
    private readonly ItemFeatureCache _features;
    private readonly SeerrClient _seerr;
    private readonly InjectionDiagnostics _diagnostics;
    private readonly PendingRatingTracker _pending;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyPulseController"/> class.
    /// </summary>
    /// <param name="userManager">User manager.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="store">Feedback store.</param>
    /// <param name="jsonStore">Concrete store (diagnostics).</param>
    /// <param name="recommendations">Recommendation service.</param>
    /// <param name="features">Feature cache.</param>
    /// <param name="seerr">Seerr client.</param>
    /// <param name="diagnostics">Injection diagnostics.</param>
    /// <param name="pending">End-of-playback tracker.</param>
    public JellyPulseController(
        IUserManager userManager,
        ILibraryManager libraryManager,
        IFeedbackStore store,
        JsonFeedbackStore jsonStore,
        RecommendationService recommendations,
        ItemFeatureCache features,
        SeerrClient seerr,
        InjectionDiagnostics diagnostics,
        PendingRatingTracker pending)
    {
        _pending = pending;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _store = store;
        _jsonStore = jsonStore;
        _recommendations = recommendations;
        _features = features;
        _seerr = seerr;
        _diagnostics = diagnostics;
    }

    /// <summary>The "For You" page of the current user.</summary>
    /// <param name="userId">Optional; another user requires admin rights.</param>
    /// <param name="type">all | movie | series.</param>
    /// <param name="source">all | local | discover.</param>
    /// <param name="seed">0 = stable order, any other value reshuffles.</param>
    /// <param name="lang">UI language (Seerr titles).</param>
    /// <param name="refresh">Recompute the model now.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Rows of recommendations.</returns>
    [HttpGet("Recommendations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecommendationsResponseDto>> GetRecommendations(
        [FromQuery] Guid? userId,
        [FromQuery] string? type,
        [FromQuery] string? source,
        [FromQuery] int seed,
        [FromQuery] string? lang,
        [FromQuery] bool refresh,
        CancellationToken cancellationToken)
    {
        var user = ResolveUser(userId, out var error);
        if (user is null)
        {
            return error!;
        }

        if (refresh)
        {
            _recommendations.Invalidate(user.Id);
        }

        return await _recommendations.GetRecommendationsAsync(user, type, source, seed, lang, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Feedback state of one item (episodes / seasons resolve to their show).</summary>
    /// <param name="itemId">Item id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>State.</returns>
    [HttpGet("Feedback/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackStateDto>> GetFeedback([FromRoute, Required] Guid itemId, CancellationToken cancellationToken)
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        var item = ResolveRateableItem(itemId, user);
        if (item is null)
        {
            return NotFound();
        }

        return await _recommendations.GetStateAsync(user, item, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The title the user just finished watching, if it has no feedback yet (end-of-playback prompt).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Title or 204.</returns>
    [HttpGet("PendingRating")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<RecommendationItemDto>> GetPendingRating(CancellationToken cancellationToken)
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        var id = _pending.Take(user.Id);
        var item = id is null || Plugin.Instance?.Configuration.ShowEndOfPlaybackPrompt != true ? null : ResolveRateableItem(id.Value, user);
        if (item is null)
        {
            return NoContent();
        }

        var state = await _recommendations.GetStateAsync(user, item, cancellationToken).ConfigureAwait(false);
        if (state.Type != FeedbackType.None)
        {
            return NoContent();
        }

        var f = _features.Get(item);
        return new RecommendationItemDto
        {
            Id = item.Id.ToString("N", CultureInfo.InvariantCulture),
            Type = f.IsSeries ? "Series" : "Movie",
            Name = f.Name,
            Year = f.Year,
            PrimaryImageTag = f.PrimaryImageTag
        };
    }

    /// <summary>All feedback of the current user (export / debugging).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's document.</returns>
    [HttpGet("Feedback")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserFeedbackDocument>> GetMyFeedback(CancellationToken cancellationToken)
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        return await _store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets Like / SuperLike / Dislike / None on a library item or a Seerr (TMDb) title.</summary>
    /// <param name="request">Body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>New state.</returns>
    [HttpPost("Feedback")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackStateDto>> SetFeedback([FromBody, Required] FeedbackRequestDto request, CancellationToken cancellationToken)
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        if (request.ItemId is { } id && !id.Equals(Guid.Empty))
        {
            var item = ResolveRateableItem(id, user);
            if (item is null)
            {
                return NotFound();
            }

            await _store.SetAsync(
                user.Id,
                new FeedbackEntry { ItemId = item.Id, Type = request.Type, Name = item.Name, ItemType = item.GetBaseItemKind().ToString() },
                cancellationToken).ConfigureAwait(false);
            return await _recommendations.GetStateAsync(user, item, cancellationToken).ConfigureAwait(false);
        }

        if (request.TmdbId is > 0 && request.MediaType is "movie" or "tv")
        {
            await _store.SetExternalAsync(
                user.Id,
                new ExternalFeedbackEntry { TmdbId = request.TmdbId.Value, MediaType = request.MediaType, Type = request.Type, Name = Truncate(request.Name, 200) },
                cancellationToken).ConfigureAwait(false);
            return new FeedbackStateDto { ItemId = request.MediaType + ":" + request.TmdbId.Value.ToString(CultureInfo.InvariantCulture), Type = request.Type, Eligible = true, ItemType = request.MediaType == "tv" ? "Series" : "Movie" };
        }

        return BadRequest("Provide itemId, or tmdbId + mediaType (movie|tv).");
    }

    /// <summary>Requests a title in Seerr on behalf of the current user.</summary>
    /// <param name="request">Body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Seerr outcome.</returns>
    [HttpPost("Request")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SeerrRequestResult>> RequestTitle([FromBody, Required] SeerrRequestDto request, CancellationToken cancellationToken)
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        var cfg = Plugin.Instance!.Configuration;
        if (!cfg.IsSeerrConfigured)
        {
            return BadRequest("Seerr is not configured.");
        }

        if (!cfg.SeerrAllowRequests && !RecommendationService.IsAdmin(user))
        {
            return Forbid();
        }

        if (request.TmdbId <= 0 || request.MediaType is not ("movie" or "tv"))
        {
            return BadRequest("tmdbId and mediaType (movie|tv) are required.");
        }

        var result = await _seerr.RequestAsync(request.MediaType, request.TmdbId, user.Id, user.Username, cancellationToken).ConfigureAwait(false);
        if (result.Success)
        {
            _recommendations.Invalidate(user.Id);
        }

        return result;
    }

    /// <summary>Client settings (no secrets).</summary>
    /// <returns>Settings.</returns>
    [HttpGet("ClientConfig")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<ClientConfigDto> GetClientConfig()
    {
        var user = ResolveUser(null, out var error);
        if (user is null)
        {
            return error!;
        }

        var cfg = Plugin.Instance!.Configuration;
        return new ClientConfigDto
        {
            Version = Plugin.Instance.VersionString,
            SeerrEnabled = cfg.IsSeerrConfigured,
            CanRequest = cfg.IsSeerrConfigured && (cfg.SeerrAllowRequests || RecommendationService.IsAdmin(user)),
            ShowDetailButtons = cfg.ShowDetailButtons,
            ShowContextMenuEntries = cfg.ShowContextMenuEntries,
            ShowEndOfPlaybackPrompt = cfg.ShowEndOfPlaybackPrompt,
            SyncFavoritesAsLikes = cfg.SyncFavoritesAsLikes,
            NavigationLabel = string.IsNullOrWhiteSpace(cfg.NavigationLabel) ? null : cfg.NavigationLabel
        };
    }

    /// <summary>The browser script reports that it is running (self-check).</summary>
    /// <param name="version">Script version.</param>
    /// <returns>No content.</returns>
    [HttpPost("Diagnostics/Ping")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult Ping([FromQuery] string? version)
    {
        _diagnostics.ClientPing(Truncate(version, 40));
        return NoContent();
    }

    /// <summary>Admin self-check: injection, storage, caches, Seerr and a live recommendation run.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Report.</returns>
    [HttpGet("Diagnostics")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<DiagnosticsDto>> GetDiagnostics(CancellationToken cancellationToken)
    {
        var cfg = Plugin.Instance!.Configuration;
        var report = new DiagnosticsDto
        {
            Version = Plugin.Instance.VersionString,
            ScriptInjectionEnabled = cfg.EnableScriptInjection,
            InjectionCount = _diagnostics.InjectionCount,
            LastInjectionUtc = _diagnostics.LastInjectionUtc,
            LastInjectionError = _diagnostics.LastError,
            LastClientPingUtc = _diagnostics.LastClientPingUtc,
            LastClientVersion = _diagnostics.LastClientVersion,
            DataPath = _jsonStore.UsersPath,
            DataPathWritable = _jsonStore.IsWritable(),
            UsersWithFeedback = _store.GetKnownUsers().Count,
            CachedModels = _recommendations.CachedModels,
            CachedItemFeatures = _features.Count,
            SeerrConfigured = cfg.IsSeerrConfigured
        };

        var admin = ResolveUser(null, out _);
        if (admin is not null)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var model = await _recommendations.GetModelAsync(admin, true, cancellationToken).ConfigureAwait(false);
                var page = await _recommendations.GetRecommendationsAsync(admin, "all", "local", 0, "en", cancellationToken).ConfigureAwait(false);
                report.RecommendationTestMs = sw.ElapsedMilliseconds;
                report.RecommendationTestSections = page.Sections.Count;
                _ = model;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                report.RecommendationTestError = ex.Message;
            }
        }

        return report;
    }

    /// <summary>Tests Seerr URL + key (values from the form, or the saved ones when empty).</summary>
    /// <param name="request">Body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Outcome.</returns>
    [HttpPost("Seerr/Test")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<object>> TestSeerr([FromBody] SeerrTestDto? request, CancellationToken cancellationToken)
    {
        var cfg = Plugin.Instance!.Configuration;
        var url = string.IsNullOrWhiteSpace(request?.Url) ? cfg.SeerrUrl : request!.Url!.Trim();
        var key = string.IsNullOrWhiteSpace(request?.ApiKey) ? cfg.SeerrApiKey : request!.ApiKey!.Trim();
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
        {
            return new { Ok = false, Message = "URL and API key are required." };
        }

        var (ok, message) = await _seerr.TestAsync(url, key, cancellationToken).ConfigureAwait(false);
        return new { Ok = ok, Message = message };
    }

    /// <summary>Clears every cache (after changing weights).</summary>
    /// <returns>{ Ok: true }.</returns>
    [HttpPost("Cache/Clear")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<object> ClearCache()
    {
        _recommendations.InvalidateAll();
        _features.Clear();
        _seerr.ClearCache();
        return new { Ok = true };
    }

    /// <summary>The injected browser script (public: it is loaded before login and contains no secret).</summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult GetClientScript() => Resource("Web.ClientScript.jellypulse.js", "application/javascript");

    /// <summary>The injected stylesheet.</summary>
    /// <returns>CSS.</returns>
    [HttpGet("ClientStyle")]
    [AllowAnonymous]
    [Produces("text/css")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult GetClientStyle() => Resource("Web.ClientScript.jellypulse.css", "text/css");

    private ActionResult Resource(string name, string contentType)
    {
        var asm = typeof(Plugin).Assembly;
        var stream = asm.GetManifestResourceStream(typeof(Plugin).Namespace + "." + name);
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return File(stream, contentType + "; charset=utf-8");
    }

    /// <summary>Returns the authenticated user, or the requested one when the caller is an admin.</summary>
    private User? ResolveUser(Guid? requestedUserId, out ActionResult? error)
    {
        error = null;
        var claim = User.FindFirst(UserIdClaim)?.Value;
        var current = Guid.TryParse(claim, out var currentId) ? _userManager.GetUserById(currentId) : null;
        if (current is null)
        {
            error = Unauthorized();
            return null;
        }

        if (requestedUserId is null || requestedUserId.Value.Equals(Guid.Empty) || requestedUserId.Value.Equals(current.Id))
        {
            return current;
        }

        if (!RecommendationService.IsAdmin(current))
        {
            error = Forbid();
            return null;
        }

        var other = _userManager.GetUserById(requestedUserId.Value);
        if (other is null)
        {
            error = NotFound("User not found.");
        }

        return other;
    }

    /// <summary>Loads an item the user can see; episodes and seasons are mapped to their series.</summary>
    private BaseItem? ResolveRateableItem(Guid itemId, User user)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, user);
        if (item is null)
        {
            return null;
        }

        Guid seriesId = item switch
        {
            Episode e => e.SeriesId,
            Season s => s.SeriesId,
            _ => Guid.Empty
        };
        if (!seriesId.Equals(Guid.Empty))
        {
            item = _libraryManager.GetItemById<BaseItem>(seriesId, user);
        }

        return item is not null && RecommendationService.IsEligible(item.GetBaseItemKind()) ? item : null;
    }

    private static string? Truncate(string? value, int max)
        => value is null ? null : value.Length <= max ? value : value[..max];
}
