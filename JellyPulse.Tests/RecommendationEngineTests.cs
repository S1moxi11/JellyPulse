using System;
using System.Collections.Generic;
using System.Linq;
using JellyPulse.Configuration;
using JellyPulse.Services;
using Xunit;

namespace JellyPulse.Tests;

public class RecommendationEngineTests
{
    private static readonly PluginConfiguration Config = new();

    private static ItemFeatures Item(string name, string[] genres, string[]? directors = null, string[]? actors = null, bool series = false, float? rating = 7f)
        => new()
        {
            Id = Guid.NewGuid(),
            IsSeries = series,
            Name = name,
            CommunityRating = rating,
            Genres = genres,
            Directors = directors ?? Array.Empty<string>(),
            Actors = actors ?? Array.Empty<string>(),
            DateCreated = DateTime.UtcNow
        };

    private static (RecommendationEngine Engine, Dictionary<Guid, SparseVector> Vectors, Dictionary<string, (FeatureKind, string)> Names) Prepare(IReadOnlyCollection<ItemFeatures> catalog)
    {
        var engine = new RecommendationEngine(Config);
        var idf = RecommendationEngine.BuildIdf(catalog);
        var names = new Dictionary<string, (FeatureKind, string)>();
        foreach (var f in catalog)
        {
            foreach (var (key, kind, name) in RecommendationEngine.EnumerateTraits(f))
            {
                names.TryAdd(key, (kind, name));
            }
        }

        return (engine, catalog.ToDictionary(f => f.Id, f => engine.Vectorize(f, idf)), names);
    }

    [Fact]
    public void SuperLikedDirectorAndGenreRankFirst()
    {
        var interstellar = Item("Interstellar", new[] { "Science Fiction", "Drama" }, new[] { "Christopher Nolan" });
        var inception = Item("Inception", new[] { "Science Fiction", "Action" }, new[] { "Christopher Nolan" });
        var arrival = Item("Arrival", new[] { "Science Fiction", "Drama" }, new[] { "Denis Villeneuve" });
        var romcom = Item("Love Actually", new[] { "Romance", "Comedy" }, new[] { "Richard Curtis" });
        var catalog = new[] { interstellar, inception, arrival, romcom };
        var (engine, vectors, names) = Prepare(catalog);

        var profile = RecommendationEngine.BuildProfile(
            new[] { new TasteSignal(interstellar, SignalKind.SuperLike, Config.SuperLikeWeight, DateTime.UtcNow) },
            f => vectors[f.Id]);
        var ranked = engine.Rank(profile, catalog.Where(c => c != interstellar).Select(c => (c, vectors[c.Id])), names);

        Assert.Equal("Inception", ranked[0].Features.Name);
        Assert.Equal("Love Actually", ranked[^1].Features.Name);
        Assert.Contains(ranked[0].Reasons, r => r.Value == "Christopher Nolan");
    }

    [Fact]
    public void DislikePenalisesSimilarTitles()
    {
        var horror1 = Item("Scary 1", new[] { "Horror" });
        var horror2 = Item("Scary 2", new[] { "Horror" });
        var comedy = Item("Funny", new[] { "Comedy" });
        var liked = Item("Liked comedy", new[] { "Comedy", "Horror" });
        var catalog = new[] { horror1, horror2, comedy, liked };
        var (engine, vectors, names) = Prepare(catalog);

        var profile = RecommendationEngine.BuildProfile(
            new[]
            {
                new TasteSignal(liked, SignalKind.Like, Config.LikeWeight, DateTime.UtcNow),
                new TasteSignal(horror1, SignalKind.Dislike, Config.DislikeWeight, DateTime.UtcNow)
            },
            f => vectors[f.Id]);
        var ranked = engine.Rank(profile, new[] { (horror2, vectors[horror2.Id]), (comedy, vectors[comedy.Id]) }, names);

        Assert.Equal("Funny", ranked[0].Features.Name);
    }

    [Fact]
    public void DiversifyAvoidsNearDuplicatesAndReshuffleChangesOrder()
    {
        var items = Enumerable.Range(0, 40)
            .Select(i => Item("T" + i, new[] { i % 2 == 0 ? "Action" : "Drama", "G" + (i % 7) }))
            .ToList();
        var (_, vectors, _) = Prepare(items);
        var ranked = items.Select((f, i) => new ScoredItem { Features = f, Vector = vectors[f.Id], Score = 1.0 - (i * 0.01) }).ToList();

        var stable1 = RecommendationEngine.Diversify(ranked, 10, 0, 0.25);
        var stable2 = RecommendationEngine.Diversify(ranked, 10, 0, 0.25);
        var shuffled = RecommendationEngine.Diversify(ranked, 10, 12345, 0.25);

        Assert.Equal(10, stable1.Count);
        Assert.Equal(stable1.Select(s => s.Features.Id), stable2.Select(s => s.Features.Id));
        Assert.NotEqual(stable1.Select(s => s.Features.Id), shuffled.Select(s => s.Features.Id));
        Assert.Equal(10, stable1.Select(s => s.Features.Id).Distinct().Count());
    }

    [Fact]
    public void WatchHistoryDecaysWithAge()
    {
        var engine = new RecommendationEngine(Config);
        var recent = engine.WatchedWeight(DateTime.UtcNow, 1);
        var halfLife = engine.WatchedWeight(DateTime.UtcNow.AddDays(-Config.WatchHistoryHalfLifeDays), 1);

        Assert.Equal(Config.WatchHistoryWeight, recent, 3);
        Assert.Equal(Config.WatchHistoryWeight / 2, halfLife, 2);
    }

    [Fact]
    public void ColdStartPrefersWellRatedRecentTitles()
    {
        var good = Item("Good", new[] { "Drama" }, rating: 8.5f);
        var bad = Item("Bad", new[] { "Drama" }, rating: 4.5f);
        var (_, vectors, _) = Prepare(new[] { good, bad });

        var ranked = RecommendationEngine.RankPopular(new[] { (bad, vectors[bad.Id]), (good, vectors[good.Id]) });

        Assert.Equal("Good", ranked[0].Features.Name);
    }
}
