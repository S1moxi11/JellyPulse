using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;

namespace JellyPulse.Services;

/// <summary>
/// Keeps caches fresh: item metadata edits invalidate item features, and favorites / watched changes
/// invalidate the user's recommendations (so the native heart on TV / mobile apps feeds the page too).
/// </summary>
public sealed class LibraryEventsService : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ItemFeatureCache _features;
    private readonly RecommendationService _recommendations;
    private readonly PendingRatingTracker _pending;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryEventsService"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="features">Feature cache.</param>
    /// <param name="recommendations">Recommendation service.</param>
    /// <param name="pending">End-of-playback tracker.</param>
    public LibraryEventsService(ILibraryManager libraryManager, IUserDataManager userDataManager, ItemFeatureCache features, RecommendationService recommendations, PendingRatingTracker pending)
    {
        _pending = pending;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _features = features;
        _recommendations = recommendations;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemUpdated += OnItemChanged;
        _libraryManager.ItemRemoved += OnItemChanged;
        _userDataManager.UserDataSaved += OnUserDataSaved;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemUpdated -= OnItemChanged;
        _libraryManager.ItemRemoved -= OnItemChanged;
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        return Task.CompletedTask;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not null)
        {
            _features.Invalidate(e.Item.Id);
        }
    }

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e)
    {
        if (e.Item is null)
        {
            return;
        }

        var kind = e.Item.GetBaseItemKind();
        if (kind is not (BaseItemKind.Movie or BaseItemKind.Series or BaseItemKind.Episode or BaseItemKind.Season))
        {
            return;
        }

        // Progress reports fire every few seconds during playback: only react to meaningful changes.
        if (e.SaveReason is UserDataSaveReason.UpdateUserRating or UserDataSaveReason.TogglePlayed or UserDataSaveReason.PlaybackFinished or UserDataSaveReason.UpdateUserData)
        {
            _recommendations.Invalidate(e.UserId);
        }

        // Watched to the end → offer a quick rating in the web client (episodes rate their show).
        if (e.SaveReason == UserDataSaveReason.PlaybackFinished && e.UserData?.Played == true)
        {
            var target = e.Item is Episode ep ? ep.SeriesId : (kind == BaseItemKind.Movie ? e.Item.Id : Guid.Empty);
            if (!target.Equals(Guid.Empty))
            {
                _pending.Record(e.UserId, target);
            }
        }
    }
}
