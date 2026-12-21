using System;
using System.Collections.Generic;

namespace JellyPulse.Services;

/// <summary>
/// TMDb genre ids → names in English and French, so Seerr titles can be matched against
/// the genre part of the taste profile (Jellyfin stores genre names in the metadata language).
/// </summary>
public static class TmdbGenres
{
    private static readonly Dictionary<int, string[]> Names = new()
    {
        [28] = new[] { "Action" },
        [12] = new[] { "Adventure", "Aventure" },
        [16] = new[] { "Animation" },
        [35] = new[] { "Comedy", "Comédie" },
        [80] = new[] { "Crime", "Policier" },
        [99] = new[] { "Documentary", "Documentaire" },
        [18] = new[] { "Drama", "Drame" },
        [10751] = new[] { "Family", "Familial" },
        [14] = new[] { "Fantasy", "Fantastique" },
        [36] = new[] { "History", "Histoire" },
        [27] = new[] { "Horror", "Horreur" },
        [10402] = new[] { "Music", "Musique" },
        [9648] = new[] { "Mystery", "Mystère" },
        [10749] = new[] { "Romance" },
        [878] = new[] { "Science Fiction", "Science-Fiction" },
        [10770] = new[] { "TV Movie", "Téléfilm" },
        [53] = new[] { "Thriller" },
        [10752] = new[] { "War", "Guerre" },
        [37] = new[] { "Western" },
        [10759] = new[] { "Action & Adventure", "Action", "Adventure", "Aventure" },
        [10762] = new[] { "Kids", "Enfants" },
        [10763] = new[] { "News", "Actualités" },
        [10764] = new[] { "Reality", "Téléréalité" },
        [10765] = new[] { "Sci-Fi & Fantasy", "Science-Fiction & Fantastique", "Science Fiction", "Science-Fiction", "Fantasy", "Fantastique" },
        [10766] = new[] { "Soap", "Feuilleton" },
        [10767] = new[] { "Talk" },
        [10768] = new[] { "War & Politics", "Guerre & Politique" }
    };

    /// <summary>Gets the known names of a TMDb genre.</summary>
    /// <param name="id">TMDb genre id.</param>
    /// <returns>Names (possibly empty).</returns>
    public static IReadOnlyList<string> Get(int id) => Names.TryGetValue(id, out var n) ? n : Array.Empty<string>();
}
