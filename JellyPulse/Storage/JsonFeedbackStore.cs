using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JellyPulse.Models;
using Microsoft.Extensions.Logging;

namespace JellyPulse.Storage;

/// <summary>
/// One small JSON file per user under …/plugins/configurations/JellyPulse/data/users.
/// Writes are atomic (temp file + rename) and serialized per user; reads are served from memory.
/// </summary>
public sealed class JsonFeedbackStore : IFeedbackStore, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ILogger<JsonFeedbackStore> _logger;
    private readonly string _usersPath;
    private readonly ConcurrentDictionary<Guid, UserFeedbackDocument> _cache = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonFeedbackStore"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public JsonFeedbackStore(ILogger<JsonFeedbackStore> logger)
    {
        _logger = logger;
        var root = Plugin.Instance?.DataPath
            ?? throw new InvalidOperationException("JellyPulse plugin is not initialised.");
        _usersPath = Path.Combine(root, "users");
        Directory.CreateDirectory(_usersPath);
    }

    /// <inheritdoc />
    public event EventHandler<Guid>? FeedbackChanged;

    /// <summary>Gets the folder holding user files (diagnostics).</summary>
    public string UsersPath => _usersPath;

    /// <inheritdoc />
    public async Task<UserFeedbackDocument> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var doc = await LoadAsync(userId, cancellationToken).ConfigureAwait(false);
        var gate = GetLock(userId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Clone(doc);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public Task SetAsync(Guid userId, FeedbackEntry entry, CancellationToken cancellationToken)
        => MutateAsync(
            userId,
            doc =>
            {
                if (entry.Type == FeedbackType.None)
                {
                    return doc.Items.Remove(entry.ItemId);
                }

                entry.UpdatedUtc = DateTime.UtcNow;
                doc.Items[entry.ItemId] = entry;
                return true;
            },
            cancellationToken);

    /// <inheritdoc />
    public Task SetExternalAsync(Guid userId, ExternalFeedbackEntry entry, CancellationToken cancellationToken)
        => MutateAsync(
            userId,
            doc =>
            {
                var key = ExternalFeedbackEntry.Key(entry.MediaType, entry.TmdbId);
                if (entry.Type == FeedbackType.None)
                {
                    return doc.External.Remove(key);
                }

                entry.UpdatedUtc = DateTime.UtcNow;
                doc.External[key] = entry;
                return true;
            },
            cancellationToken);

    /// <inheritdoc />
    public IReadOnlyList<Guid> GetKnownUsers()
    {
        try
        {
            return Directory.EnumerateFiles(_usersPath, "*.json")
                .Select(f => Guid.TryParse(Path.GetFileNameWithoutExtension(f), out var id) ? id : Guid.Empty)
                .Where(id => !id.Equals(Guid.Empty))
                .ToList();
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "JellyPulse: cannot list user files in {Path}", _usersPath);
            return Array.Empty<Guid>();
        }
    }

    /// <inheritdoc />
    public void Delete(Guid userId)
    {
        _cache.TryRemove(userId, out _);
        var file = GetFile(userId);
        if (File.Exists(file))
        {
            File.Delete(file);
        }

        FeedbackChanged?.Invoke(this, userId);
    }

    /// <summary>Checks that the data folder is writable (diagnostics).</summary>
    /// <returns>True when a file can be written.</returns>
    public bool IsWritable()
    {
        try
        {
            var probe = Path.Combine(_usersPath, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }
    }

    private async Task MutateAsync(Guid userId, Func<UserFeedbackDocument, bool> mutation, CancellationToken cancellationToken)
    {
        var doc = await LoadAsync(userId, cancellationToken).ConfigureAwait(false);
        var gate = GetLock(userId);
        bool changed;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            changed = mutation(doc);
            if (changed)
            {
                await SaveAsync(doc, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }

        if (changed)
        {
            FeedbackChanged?.Invoke(this, userId);
        }
    }

    private async Task<UserFeedbackDocument> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(userId, out var cached))
        {
            return cached;
        }

        var gate = GetLock(userId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(userId, out cached))
            {
                return cached;
            }

            var doc = new UserFeedbackDocument { UserId = userId };
            var file = GetFile(userId);
            if (File.Exists(file))
            {
                try
                {
                    var stream = File.OpenRead(file);
                    await using (stream.ConfigureAwait(false))
                    {
                        doc = await JsonSerializer.DeserializeAsync<UserFeedbackDocument>(stream, JsonOptions, cancellationToken).ConfigureAwait(false)
                              ?? doc;
                    }
                }
                catch (JsonException ex)
                {
                    // Keep the broken file for manual recovery and start fresh.
                    _logger.LogError(ex, "JellyPulse: corrupted feedback file {File}, it is renamed to .bak", file);
                    File.Move(file, file + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".bak", true);
                }
            }

            doc.UserId = userId;
            doc.Items ??= new();
            doc.External ??= new();
            _cache[userId] = doc;
            return doc;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task SaveAsync(UserFeedbackDocument doc, CancellationToken cancellationToken)
    {
        var file = GetFile(doc.UserId);
        var tmp = file + ".tmp";
        var stream = File.Create(tmp);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, doc, JsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(tmp, file, true);
    }

    private static UserFeedbackDocument Clone(UserFeedbackDocument doc) => new()
    {
        SchemaVersion = doc.SchemaVersion,
        UserId = doc.UserId,
        Items = doc.Items.ToDictionary(
            kv => kv.Key,
            kv => new FeedbackEntry { ItemId = kv.Value.ItemId, Type = kv.Value.Type, UpdatedUtc = kv.Value.UpdatedUtc, Name = kv.Value.Name, ItemType = kv.Value.ItemType }),
        External = doc.External.ToDictionary(
            kv => kv.Key,
            kv => new ExternalFeedbackEntry { TmdbId = kv.Value.TmdbId, MediaType = kv.Value.MediaType, Type = kv.Value.Type, UpdatedUtc = kv.Value.UpdatedUtc, Name = kv.Value.Name },
            StringComparer.Ordinal)
    };

    private string GetFile(Guid userId) => Path.Combine(_usersPath, userId.ToString("N", CultureInfo.InvariantCulture) + ".json");

    private SemaphoreSlim GetLock(Guid userId) => _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
}
