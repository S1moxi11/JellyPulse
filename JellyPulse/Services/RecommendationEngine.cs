using System;
using System.Collections.Generic;
using System.Linq;
using JellyPulse.Configuration;

namespace JellyPulse.Services;

/// <summary>
/// A sparse, L2-normalisable feature vector ("g:drama" → weight).
/// </summary>
public sealed class SparseVector : Dictionary<string, double>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SparseVector"/> class.
    /// </summary>
    public SparseVector()
        : base(StringComparer.Ordinal)
    {
    }

    /// <summary>Gets the euclidean norm.</summary>
    public double Norm => Math.Sqrt(Values.Sum(v => v * v));

    /// <summary>Adds <paramref name="other"/> × <paramref name="factor"/> to this vector.</summary>
    /// <param name="other">Vector to add.</param>
    /// <param name="factor">Multiplier.</param>
    public void AddScaled(SparseVector other, double factor)
    {
        foreach (var (k, v) in other)
        {
            this[k] = TryGetValue(k, out var cur) ? cur + (v * factor) : v * factor;
        }
    }

    /// <summary>Dot product (iterates over the smaller vector).</summary>
    /// <param name="other">Other vector.</param>
    /// <returns>Dot product.</returns>
    public double Dot(SparseVector other)
    {
        var (small, large) = Count <= other.Count ? (this, other) : (other, this);
        double sum = 0;
        foreach (var (k, v) in small)
        {
            if (large.TryGetValue(k, out var w))
            {
                sum += v * w;
            }
        }

        return sum;
    }

    /// <summary>Cosine similarity.</summary>
    /// <param name="other">Other vector.</param>
    /// <returns>Value in [-1, 1].</returns>
    public double Cosine(SparseVector other)
    {
        var n = Norm * other.Norm;
        return n <= 0 ? 0 : Dot(other) / n;
    }
}

/// <summary>Why a title was recommended (a trait shared with the user's taste).</summary>
/// <param name="Kind">Trait kind.</param>
/// <param name="Value">Display value (e.g. "Science Fiction", "Denis Villeneuve").</param>
public sealed record Reason(FeatureKind Kind, string Value);

/// <summary>Kind of taste signal.</summary>
public enum SignalKind
{
    /// <summary>SuperLike.</summary>
    SuperLike,

    /// <summary>Like.</summary>
    Like,

    /// <summary>Native favorite mirrored as Like.</summary>
    Favorite,

    /// <summary>Watched movie / episodes of a show.</summary>
    Watched,

    /// <summary>Dislike.</summary>
    Dislike
}

/// <summary>One input of the taste profile.</summary>
/// <param name="Features">The title.</param>
/// <param name="Kind">Signal kind.</param>
/// <param name="Weight">Signed weight (already includes decay).</param>
/// <param name="Date">When it happened.</param>
public sealed record TasteSignal(ItemFeatures Features, SignalKind Kind, double Weight, DateTime Date);

/// <summary>A candidate with its score.</summary>
public sealed class ScoredItem
{
    /// <summary>Gets the title.</summary>
    public required ItemFeatures Features { get; init; }

    /// <summary>Gets the content vector.</summary>
    public required SparseVector Vector { get; init; }

    /// <summary>Gets or sets the final score in [0, 1].</summary>
    public double Score { get; set; }

    /// <summary>Gets or sets the reasons.</summary>
    public IReadOnlyList<Reason> Reasons { get; set; } = Array.Empty<Reason>();
}

/// <summary>
/// Pure content-based recommendation algorithm (no Jellyfin dependency, unit-testable).
/// <para>
/// 1. Every title becomes a TF-IDF-like sparse vector of its traits (genres, tags, studios, directors, writers, cast),
///    each trait kind weighted by the admin settings and divided by √(count) so long tag lists do not dominate.
/// 2. The user's taste profile = Σ signalWeight × normalised(vector) over SuperLikes, Likes, favorites,
///    watch history (time-decayed) and Dislikes (negative weight).
/// 3. score = (1 − q) × cosine(profile, candidate) / max + q × communityRating/10, then a light MMR pass keeps rows varied.
/// </para>
/// </summary>
public sealed class RecommendationEngine
{
    private readonly PluginConfiguration _config;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecommendationEngine"/> class.
    /// </summary>
    /// <param name="config">Weights.</param>
    public RecommendationEngine(PluginConfiguration config)
    {
        _config = config;
    }

    /// <summary>Builds inverse document frequencies over a catalog: rare traits weigh more than "Drama".</summary>
    /// <param name="catalog">All titles the user can see.</param>
    /// <returns>idf per feature key.</returns>
    public static Dictionary<string, double> BuildIdf(IReadOnlyCollection<ItemFeatures> catalog)
    {
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in catalog)
        {
            foreach (var (key, _, _) in EnumerateTraits(f))
            {
                df[key] = df.TryGetValue(key, out var c) ? c + 1 : 1;
            }
        }

        var n = Math.Max(1, catalog.Count);
        var idf = new Dictionary<string, double>(df.Count, StringComparer.Ordinal);
        foreach (var (key, count) in df)
        {
            idf[key] = Math.Log(1.0 + ((double)n / (1 + count)));
        }

        return idf;
    }

    /// <summary>Feature key of a trait.</summary>
    /// <param name="kind">Kind.</param>
    /// <param name="value">Raw value.</param>
    /// <returns>e.g. "g:science fiction".</returns>
    public static string Key(FeatureKind kind, string value) => kind switch
    {
        FeatureKind.Genre => "g:",
        FeatureKind.Tag => "t:",
        FeatureKind.Studio => "s:",
        FeatureKind.Director => "d:",
        FeatureKind.Writer => "w:",
        _ => "a:"
    } + value.Trim().ToLowerInvariant();

    /// <summary>Converts a title into its weighted vector.</summary>
    /// <param name="f">Title.</param>
    /// <param name="idf">IDF table (missing keys get a neutral 1).</param>
    /// <returns>Vector.</returns>
    public SparseVector Vectorize(ItemFeatures f, IReadOnlyDictionary<string, double> idf)
    {
        var v = new SparseVector();
        Add(v, f.Genres, FeatureKind.Genre, _config.GenreWeight, idf);
        Add(v, f.Tags, FeatureKind.Tag, _config.TagWeight, idf);
        Add(v, f.Studios, FeatureKind.Studio, _config.StudioWeight, idf);
        Add(v, f.Directors, FeatureKind.Director, _config.DirectorWeight, idf);
        Add(v, f.Writers, FeatureKind.Writer, _config.WriterWeight, idf);
        Add(v, f.Actors, FeatureKind.Actor, _config.ActorWeight, idf);
        return v;
    }

    /// <summary>Builds the taste profile from signals.</summary>
    /// <param name="signals">Signals.</param>
    /// <param name="vectorOf">Vector lookup.</param>
    /// <returns>The profile vector.</returns>
    public static SparseVector BuildProfile(IEnumerable<TasteSignal> signals, Func<ItemFeatures, SparseVector> vectorOf)
    {
        var profile = new SparseVector();
        foreach (var s in signals)
        {
            var v = vectorOf(s.Features);
            var norm = v.Norm;
            if (norm > 0 && s.Weight != 0)
            {
                profile.AddScaled(v, s.Weight / norm);
            }
        }

        return profile;
    }

    /// <summary>Scores and sorts candidates against the profile.</summary>
    /// <param name="profile">Taste profile.</param>
    /// <param name="candidates">Candidates with their vectors.</param>
    /// <param name="displayNames">Feature key → display name.</param>
    /// <returns>Candidates sorted by descending score.</returns>
    public List<ScoredItem> Rank(SparseVector profile, IEnumerable<(ItemFeatures Features, SparseVector Vector)> candidates, IReadOnlyDictionary<string, (FeatureKind Kind, string Name)> displayNames)
    {
        var profileNorm = profile.Norm;
        var raw = new List<(ItemFeatures F, SparseVector V, double Sim)>();
        foreach (var (f, v) in candidates)
        {
            var n = v.Norm * profileNorm;
            var sim = n <= 0 ? 0 : profile.Dot(v) / n;
            raw.Add((f, v, sim));
        }

        var maxSim = raw.Count == 0 ? 0 : raw.Max(r => r.Sim);
        var q = Math.Clamp(_config.QualityBlend, 0, 1);
        var list = new List<ScoredItem>(raw.Count);
        foreach (var (f, v, sim) in raw)
        {
            var simNorm = maxSim > 0 ? Math.Max(0, sim) / maxSim : 0;
            list.Add(new ScoredItem
            {
                Features = f,
                Vector = v,
                Score = ((1 - q) * simNorm) + (q * Quality(f)),
                Reasons = Explain(profile, v, displayNames)
            });
        }

        list.Sort((a, b) => b.Score.CompareTo(a.Score));
        return list;
    }

    /// <summary>Cold start: no signal yet → well rated and recently added titles.</summary>
    /// <param name="candidates">Candidates.</param>
    /// <returns>Sorted list.</returns>
    public static List<ScoredItem> RankPopular(IEnumerable<(ItemFeatures Features, SparseVector Vector)> candidates)
    {
        var now = DateTime.UtcNow;
        return candidates
            .Select(c =>
            {
                var ageDays = Math.Max(0, (now - c.Features.DateCreated).TotalDays);
                var recency = Math.Exp(-ageDays / 120.0);
                return new ScoredItem { Features = c.Features, Vector = c.Vector, Score = (0.7 * Quality(c.Features)) + (0.3 * recency) };
            })
            .OrderByDescending(s => s.Score)
            .ToList();
    }

    /// <summary>
    /// Picks <paramref name="count"/> items with Maximal Marginal Relevance so a row is not 10 times the same franchise.
    /// With a non-zero <paramref name="seed"/> (Reshuffle) scores get random noise and the pool is wider.
    /// </summary>
    /// <param name="ranked">Sorted candidates.</param>
    /// <param name="count">Items wanted.</param>
    /// <param name="seed">0 = deterministic.</param>
    /// <param name="exploration">Noise amplitude (0-1).</param>
    /// <param name="lambda">Relevance vs diversity (1 = relevance only).</param>
    /// <returns>Selection.</returns>
    public static List<ScoredItem> Diversify(IReadOnlyList<ScoredItem> ranked, int count, int seed, double exploration, double lambda = 0.8)
    {
        if (count <= 0 || ranked.Count == 0)
        {
            return new List<ScoredItem>();
        }

        var poolSize = Math.Min(ranked.Count, count * (seed == 0 ? 3 : 6));
        var rng = seed == 0 ? null : new Random(seed);
        var e = Math.Clamp(exploration, 0, 1);
        var pool = ranked.Take(poolSize)
            .Select(s => (Item: s, Score: rng is null ? s.Score : s.Score * (1 + (e * ((rng.NextDouble() * 2) - 1)))))
            .ToList();

        var selected = new List<ScoredItem>(count);
        while (selected.Count < count && pool.Count > 0)
        {
            var bestIndex = 0;
            var bestValue = double.MinValue;
            for (var i = 0; i < pool.Count; i++)
            {
                var redundancy = 0.0;
                foreach (var s in selected)
                {
                    redundancy = Math.Max(redundancy, pool[i].Item.Vector.Cosine(s.Vector));
                }

                var value = (lambda * pool[i].Score) - ((1 - lambda) * redundancy);
                if (value > bestValue)
                {
                    bestValue = value;
                    bestIndex = i;
                }
            }

            selected.Add(pool[bestIndex].Item);
            pool.RemoveAt(bestIndex);
        }

        return selected;
    }

    /// <summary>Signal weight for watch history with exponential decay.</summary>
    /// <param name="lastPlayed">Last play date.</param>
    /// <param name="strength">0-1 (e.g. share of a show that was watched).</param>
    /// <returns>Weight.</returns>
    public double WatchedWeight(DateTime? lastPlayed, double strength)
    {
        var halfLife = Math.Max(1, _config.WatchHistoryHalfLifeDays);
        var ageDays = lastPlayed is null ? halfLife : Math.Max(0, (DateTime.UtcNow - lastPlayed.Value).TotalDays);
        return _config.WatchHistoryWeight * Math.Clamp(strength, 0, 1) * Math.Pow(0.5, ageDays / halfLife);
    }

    /// <summary>Iterates (key, kind, display) over every trait of a title.</summary>
    /// <param name="f">Title.</param>
    /// <returns>Traits.</returns>
    public static IEnumerable<(string Key, FeatureKind Kind, string Name)> EnumerateTraits(ItemFeatures f)
    {
        foreach (var g in f.Genres)
        {
            yield return (Key(FeatureKind.Genre, g), FeatureKind.Genre, g);
        }

        foreach (var t in f.Tags)
        {
            yield return (Key(FeatureKind.Tag, t), FeatureKind.Tag, t);
        }

        foreach (var s in f.Studios)
        {
            yield return (Key(FeatureKind.Studio, s), FeatureKind.Studio, s);
        }

        foreach (var d in f.Directors)
        {
            yield return (Key(FeatureKind.Director, d), FeatureKind.Director, d);
        }

        foreach (var w in f.Writers)
        {
            yield return (Key(FeatureKind.Writer, w), FeatureKind.Writer, w);
        }

        foreach (var a in f.Actors)
        {
            yield return (Key(FeatureKind.Actor, a), FeatureKind.Actor, a);
        }
    }

    private static double Quality(ItemFeatures f)
        => f.CommunityRating is { } r ? Math.Clamp((r - 4.0) / 5.0, 0, 1) : 0.4;

    private static void Add(SparseVector v, IReadOnlyList<string> values, FeatureKind kind, double weight, IReadOnlyDictionary<string, double> idf)
    {
        if (values.Count == 0 || weight <= 0)
        {
            return;
        }

        var per = weight / Math.Sqrt(values.Count);
        foreach (var value in values)
        {
            var key = Key(kind, value);
            var w = per * (idf.TryGetValue(key, out var i) ? i : 1.0);
            v[key] = v.TryGetValue(key, out var cur) ? Math.Max(cur, w) : w;
        }
    }

    private static List<Reason> Explain(SparseVector profile, SparseVector v, IReadOnlyDictionary<string, (FeatureKind Kind, string Name)> names)
    {
        var contributions = new List<(string Key, double Value)>();
        foreach (var (k, w) in v)
        {
            if (profile.TryGetValue(k, out var p) && p > 0)
            {
                contributions.Add((k, p * w));
            }
        }

        contributions.Sort((a, b) => b.Value.CompareTo(a.Value));
        var reasons = new List<Reason>(2);
        foreach (var (key, _) in contributions)
        {
            if (!names.TryGetValue(key, out var n))
            {
                continue;
            }

            // Prefer two different kinds ("Thriller · Denis Villeneuve" rather than "Thriller · Drama").
            if (reasons.Count == 1 && reasons[0].Kind == n.Kind && contributions.Count > 2)
            {
                continue;
            }

            reasons.Add(new Reason(n.Kind, n.Name));
            if (reasons.Count == 2)
            {
                break;
            }
        }

        if (reasons.Count < 2 && contributions.Count > 0)
        {
            foreach (var (key, _) in contributions)
            {
                if (names.TryGetValue(key, out var n) && !reasons.Any(r => r.Value == n.Name))
                {
                    reasons.Add(new Reason(n.Kind, n.Name));
                    if (reasons.Count == 2)
                    {
                        break;
                    }
                }
            }
        }

        return reasons;
    }
}
