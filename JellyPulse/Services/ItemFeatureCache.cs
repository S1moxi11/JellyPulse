using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace JellyPulse.Services;

/// <summary>
/// Server-wide, lazily filled cache of <see cref="ItemFeatures"/>. Entries are dropped when Jellyfin
/// updates or removes an item, so metadata edits are picked up automatically.
/// </summary>
public sealed class ItemFeatureCache
{
    private const int BatchSize = 400;

    private readonly ILibraryManager _libraryManager;
    private readonly IImageProcessor _imageProcessor;
    private readonly ILogger<ItemFeatureCache> _logger;
    private readonly ConcurrentDictionary<Guid, ItemFeatures> _cache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemFeatureCache"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="imageProcessor">Image processor (cache tags).</param>
    /// <param name="logger">Logger.</param>
    public ItemFeatureCache(ILibraryManager libraryManager, IImageProcessor imageProcessor, ILogger<ItemFeatureCache> logger)
    {
        _libraryManager = libraryManager;
        _imageProcessor = imageProcessor;
        _logger = logger;
    }

    /// <summary>Gets the number of cached entries.</summary>
    public int Count => _cache.Count;

    /// <summary>Drops one entry.</summary>
    /// <param name="id">Item id.</param>
    public void Invalidate(Guid id) => _cache.TryRemove(id, out _);

    /// <summary>Drops everything.</summary>
    public void Clear() => _cache.Clear();

    /// <summary>
    /// Returns features for the given library items, extracting the missing ones in batches.
    /// </summary>
    /// <param name="items">Movies / Series.</param>
    /// <returns>Features keyed by item id.</returns>
    public IReadOnlyDictionary<Guid, ItemFeatures> Get(IReadOnlyList<BaseItem> items)
    {
        var result = new Dictionary<Guid, ItemFeatures>(items.Count);
        var missing = new List<BaseItem>();
        foreach (var item in items)
        {
            if (_cache.TryGetValue(item.Id, out var f))
            {
                result[item.Id] = f;
            }
            else
            {
                missing.Add(item);
            }
        }

        if (missing.Count == 0)
        {
            return result;
        }

        var maxActors = Math.Max(0, Plugin.Instance?.Configuration.MaxActorsPerItem ?? 6);

        for (var offset = 0; offset < missing.Count; offset += BatchSize)
        {
            var batch = missing.Skip(offset).Take(BatchSize).ToList();
            IReadOnlyDictionary<Guid, IReadOnlyList<PersonInfo>> people;
            try
            {
                people = _libraryManager.GetPeopleByItems(batch.Select(i => i.Id).ToList());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "JellyPulse: cannot read people, similarity will use genres/tags/studios only");
                people = new Dictionary<Guid, IReadOnlyList<PersonInfo>>();
            }

            foreach (var item in batch)
            {
                people.TryGetValue(item.Id, out var credits);
                var f = Extract(item, credits ?? Array.Empty<PersonInfo>(), maxActors);
                _cache[item.Id] = f;
                result[item.Id] = f;
            }
        }

        return result;
    }

    /// <summary>Gets (and caches) the features of one item.</summary>
    /// <param name="item">Item.</param>
    /// <returns>Features.</returns>
    public ItemFeatures Get(BaseItem item) => Get(new[] { item })[item.Id];

    private ItemFeatures Extract(BaseItem item, IReadOnlyList<PersonInfo> credits, int maxActors)
    {
        var directors = new List<string>();
        var writers = new List<string>();
        var actors = new List<(string Name, int Order)>();
        foreach (var p in credits)
        {
            if (string.IsNullOrWhiteSpace(p.Name))
            {
                continue;
            }

            switch (p.Type)
            {
                case PersonKind.Director:
                    directors.Add(p.Name);
                    break;
                case PersonKind.Writer:
                case PersonKind.Creator:
                    writers.Add(p.Name);
                    break;
                case PersonKind.Actor:
                    actors.Add((p.Name, p.SortOrder ?? int.MaxValue));
                    break;
            }
        }

        int? tmdb = null;
        if (item.TryGetProviderId(MetadataProvider.Tmdb, out var tmdbString)
            && int.TryParse(tmdbString, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            tmdb = parsed;
        }

        var overview = item.Overview;
        if (overview is { Length: > 320 })
        {
            overview = overview[..317].TrimEnd() + "…";
        }

        return new ItemFeatures
        {
            Id = item.Id,
            IsSeries = item.GetBaseItemKind() == BaseItemKind.Series,
            Name = item.Name ?? string.Empty,
            Year = item.ProductionYear,
            CommunityRating = item.CommunityRating,
            OfficialRating = item.OfficialRating,
            Overview = overview,
            DateCreated = item.DateCreated,
            TmdbId = tmdb,
            PrimaryImageTag = GetTag(item, ImageType.Primary),
            BackdropImageTag = GetTag(item, ImageType.Backdrop),
            Genres = Distinct(item.Genres),
            Tags = Distinct(item.Tags),
            Studios = Distinct(item.Studios),
            Directors = Distinct(directors),
            Writers = Distinct(writers),
            Actors = actors.OrderBy(a => a.Order).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(maxActors).ToArray()
        };
    }

    private string? GetTag(BaseItem item, ImageType type)
    {
        try
        {
            return item.HasImage(type, 0) ? _imageProcessor.GetImageCacheTag(item, item.GetImageInfo(type, 0)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string[] Distinct(IEnumerable<string>? values)
        => values is null
            ? Array.Empty<string>()
            : values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
