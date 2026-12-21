using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using JellyPulse.Api.Models;
using JellyPulse.Configuration;
using JellyPulse.Models;
using JellyPulse.Storage;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace JellyPulse.Services;

/// <summary>
/// Glue between Jellyfin, the feedback store, the engine and Seerr. Caches one <see cref="UserModel"/> per user.
/// </summary>
public sealed class RecommendationService : IDisposable
{
    private const int MaxRanked = 600;
    private const int MaxSimilarPerSeed = 80;
    private const int MaxSeeds = 5;

    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IUserManager _userManager;
    private readonly IFeedbackStore _store;
    private readonly ItemFeatureCache _features;
    private readonly SeerrClient _seerr;
    private readonly ILogger<RecommendationService> _logger;
    private readonly ConcurrentDictionary<Guid, UserModel> _models = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RecommendationService"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="store">Feedback store.</param>
    /// <param name="features">Feature cache.</param>
    /// <param name="seerr">Seerr client.</param>
    /// <param name="logger">Logger.</param>
    public RecommendationService(
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        IUserManager userManager,
        IFeedbackStore store,
        ItemFeatureCache features,
        SeerrClient seerr,
        ILogger<RecommendationService> logger)
    {
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _userManager = userManager;
        _store = store;
        _features = features;
        _seerr = seerr;
        _logger = logger;
        _store.FeedbackChanged += OnFeedbackChanged;
    }

    /// <summary>Gets the number of cached models.</summary>
    public int CachedModels => _models.Count;

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>Marks the user's model as stale (recomputed lazily on next request).</summary>
    /// <param name="userId">User id.</param>
    public void Invalidate(Guid userId) => _models.TryRemove(userId, out _);

    /// <summary>Drops every cached model.</summary>
    public void InvalidateAll() => _models.Clear();

    /// <summary>Returns the cached model or computes a new one.</summary>
    /// <param name="user">User.</param>
    /// <param name="force">Ignore the cache.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Model.</returns>
    public async Task<UserModel> GetModelAsync(User user, bool force, CancellationToken cancellationToken)
    {
        var ttl = TimeSpan.FromMinutes(Math.Max(1, Config.CacheDurationMinutes));
        if (!force && _models.TryGetValue(user.Id, out var cached) && DateTime.UtcNow - cached.ComputedUtc < ttl)
        {
            return cached;
        }

        var gate = _locks.GetOrAdd(user.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _models.TryGetValue(user.Id, out cached) && DateTime.UtcNow - cached.ComputedUtc < ttl)
            {
                return cached;
            }

            var doc = await _store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
            var sw = Stopwatch.StartNew();
            var model = Compute(user, doc);
            model.ElapsedMs = sw.ElapsedMilliseconds;
            _models[user.Id] = model;
            _logger.LogDebug("JellyPulse: model for {User} computed in {Ms} ms ({Count} candidates)", user.Username, model.ElapsedMs, model.Ranked.Count);
            return model;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Builds the For You page.</summary>
    /// <param name="user">User.</param>
    /// <param name="type">all / movie / series.</param>
    /// <param name="source">all / local / discover.</param>
    /// <param name="seed">0 = deterministic, otherwise reshuffle seed.</param>
    /// <param name="language">UI language for Seerr titles.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The page.</returns>
    public async Task<RecommendationsResponseDto> GetRecommendationsAsync(User user, string? type, string? source, int seed, string? language, CancellationToken cancellationToken)
    {
        var cfg = Config;
        var model = await GetModelAsync(user, false, cancellationToken).ConfigureAwait(false);
        var doc = await _store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);

        var typeFilter = (type ?? "all").ToLowerInvariant();
        var src = (source ?? "all").ToLowerInvariant();
        var seerrEnabled = cfg.IsSeerrConfigured;
        var includeLocal = src != "discover" || !seerrEnabled;
        var includeDiscover = seerrEnabled && src != "local";

        bool TypeOk(bool isSeries) => typeFilter switch
        {
            "movie" or "movies" => !isSeries,
            "series" or "tv" or "show" or "shows" => isSeries,
            _ => true
        };

        var response = new RecommendationsResponseDto
        {
            GeneratedUtc = model.ComputedUtc,
            ColdStart = model.ColdStart,
            SeerrEnabled = seerrEnabled,
            CanRequest = seerrEnabled && (cfg.SeerrAllowRequests || IsAdmin(user)),
            TopGenres = model.TopGenres,
            FeedbackCount = model.FeedbackCount,
            Seed = seed
        };

        var shown = new HashSet<Guid>();
        var rng = seed == 0 ? null : new Random(seed);

        if (includeLocal)
        {
            var pool = model.Ranked.Where(s => TypeOk(s.Features.IsSeries)).ToList();
            var top = RecommendationEngine.Diversify(pool, Math.Max(1, cfg.RecommendedCount), seed, cfg.ExplorationFactor);
            foreach (var s in top)
            {
                shown.Add(s.Features.Id);
            }

            response.Sections.Add(new RecommendationSectionDto
            {
                Id = model.ColdStart ? "popular" : "recommended",
                Kind = model.ColdStart ? "popular" : "recommended",
                Items = top.Select(s => ToDto(s, doc)).ToList()
            });

            foreach (var seedInfo in PickSeeds(model.Seeds, cfg.BecauseYouLovedRows, rng))
            {
                var similar = seedInfo.Similar.Where(s => TypeOk(s.Features.IsSeries)).ToList();
                var candidates = similar.Where(s => !shown.Contains(s.Features.Id)).ToList();
                if (candidates.Count < Math.Min(6, cfg.BecauseYouLovedCount))
                {
                    // Small library: everything is already in "Recommended", repeat titles rather than dropping the row.
                    candidates = similar;
                }

                var row = RecommendationEngine.Diversify(candidates, Math.Max(1, cfg.BecauseYouLovedCount), seed, cfg.ExplorationFactor, 0.9);
                if (row.Count < 3)
                {
                    continue;
                }

                foreach (var s in row)
                {
                    shown.Add(s.Features.Id);
                }

                response.Sections.Add(new RecommendationSectionDto
                {
                    Id = "because-" + seedInfo.Features.Id.ToString("N", CultureInfo.InvariantCulture),
                    Kind = seedInfo.Kind == SignalKind.Watched ? "becauseWatched" : "because",
                    SeedId = seedInfo.Features.Id.ToString("N", CultureInfo.InvariantCulture),
                    SeedName = seedInfo.Features.Name,
                    SeedSuperLike = seedInfo.Kind == SignalKind.SuperLike,
                    Items = row.Select(s => ToDto(s, doc)).ToList()
                });
            }
        }

        if (includeDiscover)
        {
            try
            {
                var lang = NormalizeLanguage(language);
                var discover = await DiscoverAsync(model, doc, TypeOk, seed, lang, cancellationToken).ConfigureAwait(false);
                if (discover.Count > 0)
                {
                    response.Sections.Add(new RecommendationSectionDto { Id = "discover", Kind = "discover", Items = discover });
                }

                // In "Discover" mode, also show per-seed discovery rows.
                if (!includeLocal || src == "discover")
                {
                    var used = new HashSet<string>(discover.Select(d => d.MediaType + ":" + d.TmdbId), StringComparer.Ordinal);
                    foreach (var seedInfo in PickSeeds(model.DiscoverSeeds.Where(s => s.Kind != SignalKind.Watched).ToList(), cfg.BecauseYouLovedRows, rng))
                    {
                        var row = await DiscoverForSeedAsync(model, doc, seedInfo, TypeOk, used, lang, cancellationToken).ConfigureAwait(false);
                        if (row.Count < 3)
                        {
                            continue;
                        }

                        response.Sections.Add(new RecommendationSectionDto
                        {
                            Id = "discover-" + seedInfo.Features.Id.ToString("N", CultureInfo.InvariantCulture),
                            Kind = "discoverBecause",
                            SeedId = seedInfo.Features.Id.ToString("N", CultureInfo.InvariantCulture),
                            SeedName = seedInfo.Features.Name,
                            SeedSuperLike = seedInfo.Kind == SignalKind.SuperLike,
                            Items = row
                        });
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "JellyPulse: Seerr discovery failed");
            }
        }

        return response;
    }

    /// <summary>Gets the feedback state of an item for a user.</summary>
    /// <param name="user">User.</param>
    /// <param name="item">Item (already access-checked).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>State.</returns>
    public async Task<FeedbackStateDto> GetStateAsync(User user, BaseItem item, CancellationToken cancellationToken)
    {
        var doc = await _store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
        var kind = item.GetBaseItemKind();
        var state = new FeedbackStateDto
        {
            ItemId = item.Id.ToString("N", CultureInfo.InvariantCulture),
            ItemType = kind.ToString(),
            Eligible = IsEligible(kind),
            Type = doc.Items.TryGetValue(item.Id, out var e) ? e.Type : FeedbackType.None
        };

        if (state.Type == FeedbackType.None && Config.SyncFavoritesAsLikes)
        {
            state.FromFavorite = _userDataManager.GetUserData(user, item)?.IsFavorite == true;
        }

        return state;
    }

    /// <summary>Movies and Series can be rated (episodes / seasons are mapped to their show by the client).</summary>
    /// <param name="kind">Item kind.</param>
    /// <returns>True when eligible.</returns>
    public static bool IsEligible(BaseItemKind kind) => kind is BaseItemKind.Movie or BaseItemKind.Series;

    /// <summary>True when the user is an administrator.</summary>
    /// <param name="user">User.</param>
    /// <returns>Admin flag.</returns>
    public static bool IsAdmin(User user) => user.HasPermission(Jellyfin.Database.Implementations.Enums.PermissionKind.IsAdministrator);

    /// <inheritdoc />
    public void Dispose()
    {
        _store.FeedbackChanged -= OnFeedbackChanged;
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }
    }

    private void OnFeedbackChanged(object? sender, Guid userId) => Invalidate(userId);

    private UserModel Compute(User user, UserFeedbackDocument doc)
    {
        var cfg = Config;
        var engine = new RecommendationEngine(cfg);

        // 1. Everything the user is allowed to see (library access + parental control are applied by Jellyfin).
        var items = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Series },
            Recursive = true,
            IsVirtualItem = false,

            // Jellyfin 12 only loads the navigations requested here: provider ids (TMDb, for Seerr) and images (tags).
            // These instances are read-only snapshots, never saved back.
            DtoOptions = new DtoOptions(false)
            {
                Fields = new[] { ItemFields.ProviderIds },
                EnableImages = true,
                EnableUserData = false,
                ImageTypes = new[] { ImageType.Primary, ImageType.Backdrop },
                ImageTypeLimit = 1
            }
        });

        var features = _features.Get(items);
        var userData = _userDataManager.GetUserDataBatch(items, user);

        // 2. Watch history: movies from their own user data, shows from their played episodes.
        var watchedSeries = new Dictionary<Guid, (int Count, DateTime? Last)>();
        var episodes = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            Recursive = true,
            IsPlayed = true,
            DtoOptions = DtoOptions.StoredColumnsOnly
        });
        if (episodes.Count > 0)
        {
            var epData = _userDataManager.GetUserDataBatch(episodes, user);
            foreach (var ep in episodes.OfType<Episode>())
            {
                if (ep.SeriesId.Equals(Guid.Empty))
                {
                    continue;
                }

                epData.TryGetValue(ep.Id, out var d);
                var last = d?.LastPlayedDate;
                watchedSeries[ep.SeriesId] = watchedSeries.TryGetValue(ep.SeriesId, out var cur)
                    ? (cur.Count + 1, Max(cur.Last, last))
                    : (1, last);
            }
        }

        // 3. Signals + exclusions.
        var signals = new List<TasteSignal>();
        var excluded = new HashSet<Guid>();
        foreach (var item in items)
        {
            if (!features.TryGetValue(item.Id, out var f))
            {
                continue;
            }

            userData.TryGetValue(item.Id, out var data);
            var hasExplicit = doc.Items.TryGetValue(item.Id, out var fb);

            if (hasExplicit)
            {
                excluded.Add(item.Id);
                var (kind, weight) = fb!.Type switch
                {
                    FeedbackType.SuperLike => (SignalKind.SuperLike, cfg.SuperLikeWeight),
                    FeedbackType.Like => (SignalKind.Like, cfg.LikeWeight),
                    FeedbackType.Dislike => (SignalKind.Dislike, cfg.DislikeWeight),
                    _ => (SignalKind.Like, 0d)
                };
                if (weight != 0)
                {
                    signals.Add(new TasteSignal(f, kind, weight, fb.UpdatedUtc));
                }
            }
            else if (cfg.SyncFavoritesAsLikes && data?.IsFavorite == true)
            {
                excluded.Add(item.Id);
                signals.Add(new TasteSignal(f, SignalKind.Favorite, cfg.LikeWeight, data.LastPlayedDate ?? f.DateCreated));
            }

            var disliked = hasExplicit && fb!.Type == FeedbackType.Dislike;
            if (f.IsSeries)
            {
                if (watchedSeries.TryGetValue(item.Id, out var w))
                {
                    if (cfg.ExcludeStartedSeries)
                    {
                        excluded.Add(item.Id);
                    }

                    if (!disliked)
                    {
                        signals.Add(new TasteSignal(f, SignalKind.Watched, engine.WatchedWeight(w.Last, w.Count / 4.0), w.Last ?? DateTime.MinValue));
                    }
                }
            }
            else if (data is not null)
            {
                if (data.Played)
                {
                    excluded.Add(item.Id);
                    if (!disliked)
                    {
                        signals.Add(new TasteSignal(f, SignalKind.Watched, engine.WatchedWeight(data.LastPlayedDate, 1.0), data.LastPlayedDate ?? DateTime.MinValue));
                    }
                }
                else if (data.PlaybackPositionTicks > 0)
                {
                    excluded.Add(item.Id); // already in "Continue watching"
                }
            }
        }

        // 4. Vectors.
        var catalog = features.Values.ToList();
        var idf = RecommendationEngine.BuildIdf(catalog);
        var names = new Dictionary<string, (FeatureKind, string)>(StringComparer.Ordinal);
        foreach (var f in catalog)
        {
            foreach (var (key, kind, name) in RecommendationEngine.EnumerateTraits(f))
            {
                names.TryAdd(key, (kind, name));
            }
        }

        var vectors = catalog.ToDictionary(f => f.Id, f => engine.Vectorize(f, idf));
        var profile = RecommendationEngine.BuildProfile(signals, f => vectors[f.Id]);
        var eligible = catalog.Where(f => !excluded.Contains(f.Id)).Select(f => (f, vectors[f.Id])).ToList();
        var coldStart = !signals.Any(s => s.Weight > 0);

        var ranked = coldStart ? RecommendationEngine.RankPopular(eligible) : engine.Rank(profile, eligible, names);
        if (ranked.Count > MaxRanked)
        {
            ranked.RemoveRange(MaxRanked, ranked.Count - MaxRanked);
        }

        // 5. Seeds for "Because you loved …" (SuperLike > Like > Favorite, most recent first), then recent watches.
        var seedSignals = signals.Where(s => s.Kind is SignalKind.SuperLike or SignalKind.Like or SignalKind.Favorite)
            .OrderBy(s => s.Kind switch { SignalKind.SuperLike => 0, SignalKind.Like => 1, _ => 2 })
            .ThenByDescending(s => s.Date)
            .Concat(signals.Where(s => s.Kind == SignalKind.Watched && s.Weight > 0.2 * cfg.WatchHistoryWeight).OrderByDescending(s => s.Date))
            .DistinctBy(s => s.Features.Id)
            .ToList();

        var seeds = new List<SeedInfo>();
        foreach (var s in seedSignals.Take(MaxSeeds))
        {
            // Only titles that really share something with the seed (not padded by rating alone).
            var similar = engine.Rank(vectors[s.Features.Id], eligible, names).Where(x => x.Reasons.Count > 0).ToList();
            if (similar.Count > MaxSimilarPerSeed)
            {
                similar.RemoveRange(MaxSimilarPerSeed, similar.Count - MaxSimilarPerSeed);
            }

            seeds.Add(new SeedInfo { Features = s.Features, Kind = s.Kind, Weight = s.Weight, Similar = similar });
        }

        var discoverSeeds = seedSignals
            .Where(s => s.Features.TmdbId is not null)
            .OrderByDescending(s => s.Weight)
            .Take(8)
            .Select(s => new SeedInfo { Features = s.Features, Kind = s.Kind, Weight = s.Weight })
            .ToList();

        var genreAffinity = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in profile)
        {
            if (key.StartsWith("g:", StringComparison.Ordinal) && names.TryGetValue(key, out var n))
            {
                genreAffinity[n.Item2] = value;
            }
        }

        return new UserModel
        {
            UserId = user.Id,
            ColdStart = coldStart,
            Ranked = ranked,
            Seeds = seeds,
            DiscoverSeeds = discoverSeeds,
            GenreAffinity = genreAffinity,
            TopGenres = genreAffinity.Where(g => g.Value > 0).OrderByDescending(g => g.Value).Take(5).Select(g => g.Key).ToList(),
            LocalTmdbKeys = catalog.Where(f => f.TmdbId is not null).Select(f => (f.IsSeries ? "tv:" : "movie:") + f.TmdbId!.Value.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal),
            FeedbackCount = doc.Items.Count + doc.External.Count
        };
    }

    private async Task<List<RecommendationItemDto>> DiscoverAsync(UserModel model, UserFeedbackDocument doc, Func<bool, bool> typeOk, int seed, string lang, CancellationToken cancellationToken)
    {
        var cfg = Config;
        var agg = new Dictionary<string, (SeerrTitle Title, double Score, string SeedName)>(StringComparer.Ordinal);
        var seeds = model.DiscoverSeeds.Take(6).ToList();

        var fetches = seeds.Select(s => _seerr.GetRecommendationsAsync(s.Features.IsSeries ? "tv" : "movie", s.Features.TmdbId!.Value, lang, cancellationToken)).ToList();
        var results = await Task.WhenAll(fetches).ConfigureAwait(false);

        for (var i = 0; i < seeds.Count; i++)
        {
            var titles = results[i];
            for (var rank = 0; rank < titles.Count; rank++)
            {
                var t = titles[rank];
                if (!Keep(model, doc, t, typeOk))
                {
                    continue;
                }

                var key = t.MediaType + ":" + t.Id;
                var gain = seeds[i].Weight * (1.0 - ((double)rank / (titles.Count + 5)));
                agg[key] = agg.TryGetValue(key, out var cur)
                    ? (cur.Title, cur.Score + gain, cur.SeedName)
                    : (t, gain, seeds[i].Features.Name);
            }
        }

        if (agg.Count == 0)
        {
            return new List<RecommendationItemDto>();
        }

        var max = agg.Values.Max(v => v.Score);
        var rng = seed == 0 ? null : new Random(seed ^ 0x5EED);
        return agg.Values
            .Select(v =>
            {
                var score = (0.7 * (v.Score / max)) + (0.15 * GenreMatch(model, v.Title)) + (0.15 * Vote(v.Title));
                if (rng is not null)
                {
                    score *= 1 + (cfg.ExplorationFactor * ((rng.NextDouble() * 2) - 1));
                }

                return (v.Title, Score: score, v.SeedName);
            })
            .OrderByDescending(v => v.Score)
            .Take(Math.Max(1, cfg.SeerrDiscoverCount))
            .Select(v => ToDto(v.Title, v.Score, v.SeedName, doc))
            .ToList();
    }

    private async Task<List<RecommendationItemDto>> DiscoverForSeedAsync(UserModel model, UserFeedbackDocument doc, SeedInfo seedInfo, Func<bool, bool> typeOk, HashSet<string> used, string lang, CancellationToken cancellationToken)
    {
        var titles = await _seerr.GetRecommendationsAsync(seedInfo.Features.IsSeries ? "tv" : "movie", seedInfo.Features.TmdbId!.Value, lang, cancellationToken).ConfigureAwait(false);
        var list = new List<RecommendationItemDto>();
        for (var rank = 0; rank < titles.Count && list.Count < Config.BecauseYouLovedCount; rank++)
        {
            var t = titles[rank];
            var key = t.MediaType + ":" + t.Id;
            if (!Keep(model, doc, t, typeOk) || !used.Add(key))
            {
                continue;
            }

            var score = (0.7 * (1.0 - ((double)rank / (titles.Count + 5)))) + (0.15 * GenreMatch(model, t)) + (0.15 * Vote(t));
            list.Add(ToDto(t, score, seedInfo.Features.Name, doc));
        }

        return list;
    }

    private static bool Keep(UserModel model, UserFeedbackDocument doc, SeerrTitle t, Func<bool, bool> typeOk)
    {
        if (t.MediaType is not ("movie" or "tv") || t.Id <= 0 || !typeOk(t.MediaType == "tv"))
        {
            return false;
        }

        var key = t.MediaType + ":" + t.Id;
        if (model.LocalTmdbKeys.Contains(key) || t.MediaInfo?.Status is 5 or 6)
        {
            return false; // already on the server (or blocklisted)
        }

        return !(doc.External.TryGetValue(key, out var fb) && fb.Type == FeedbackType.Dislike);
    }

    private static double GenreMatch(UserModel model, SeerrTitle t)
    {
        if (t.GenreIds is null || t.GenreIds.Length == 0 || model.GenreAffinity.Count == 0)
        {
            return 0;
        }

        var max = model.GenreAffinity.Values.Max();
        if (max <= 0)
        {
            return 0;
        }

        double sum = 0;
        foreach (var id in t.GenreIds)
        {
            var best = 0.0;
            foreach (var name in TmdbGenres.Get(id))
            {
                if (model.GenreAffinity.TryGetValue(name, out var w))
                {
                    best = Math.Max(best, w);
                }
            }

            sum += best;
        }

        return Math.Clamp(sum / (max * Math.Sqrt(t.GenreIds.Length)), 0, 1);
    }

    private static double Vote(SeerrTitle t)
        => t.VoteAverage is { } v && (t.VoteCount ?? 0) >= 20 ? Math.Clamp((v - 4.0) / 5.0, 0, 1) : 0.3;

    private static RecommendationItemDto ToDto(ScoredItem s, UserFeedbackDocument doc)
    {
        var f = s.Features;
        return new RecommendationItemDto
        {
            Id = f.Id.ToString("N", CultureInfo.InvariantCulture),
            Source = "local",
            Type = f.IsSeries ? "Series" : "Movie",
            Name = f.Name,
            Year = f.Year,
            CommunityRating = f.CommunityRating is { } r ? Math.Round(r, 1) : null,
            OfficialRating = f.OfficialRating,
            Overview = f.Overview,
            PrimaryImageTag = f.PrimaryImageTag,
            BackdropImageTag = f.BackdropImageTag,
            Match = Math.Clamp((int)Math.Round(s.Score * 100), 1, 99),
            Reasons = s.Reasons.Select(r => new ReasonDto(r.Kind.ToString(), r.Value)).ToList(),
            Feedback = doc.Items.TryGetValue(f.Id, out var fb) ? fb.Type : FeedbackType.None,
            TmdbId = f.TmdbId
        };
    }

    private static RecommendationItemDto ToDto(SeerrTitle t, double score, string seedName, UserFeedbackDocument doc)
    {
        var mediaType = t.MediaType ?? "movie";
        var overview = t.Overview;
        if (overview is { Length: > 320 })
        {
            overview = overview[..317].TrimEnd() + "…";
        }

        return new RecommendationItemDto
        {
            Source = "seerr",
            Type = mediaType == "tv" ? "Series" : "Movie",
            Name = t.DisplayName,
            Year = t.Year,
            CommunityRating = t.VoteAverage is { } v ? Math.Round(v, 1) : null,
            Overview = overview,
            ImageUrl = string.IsNullOrEmpty(t.PosterPath) ? null : "https://image.tmdb.org/t/p/w342" + t.PosterPath,
            Match = Math.Clamp((int)Math.Round(score * 100), 1, 99),
            Reasons = new List<ReasonDto> { new("Seed", seedName) },
            Feedback = doc.External.TryGetValue(mediaType + ":" + t.Id, out var fb) ? fb.Type : FeedbackType.None,
            TmdbId = t.Id,
            MediaType = mediaType,
            RequestStatus = t.MediaInfo?.Status switch
            {
                2 => "pending",
                3 => "processing",
                4 => "partial",
                5 => "available",
                _ => "none"
            }
        };
    }

    private static IEnumerable<SeedInfo> PickSeeds(List<SeedInfo> seeds, int count, Random? rng)
    {
        if (count <= 0 || seeds.Count == 0)
        {
            return Array.Empty<SeedInfo>();
        }

        if (rng is null)
        {
            return seeds.Take(count);
        }

        return seeds.OrderBy(_ => rng.Next()).Take(count);
    }

    private static string NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return "en";
        }

        var l = language.Trim();
        var dash = l.IndexOfAny(new[] { '-', '_' });
        return (dash > 0 ? l[..dash] : l).ToLowerInvariant();
    }

    private static DateTime? Max(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : (a > b ? a : b);
}
