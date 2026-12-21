using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JellyPulse.Services;
using JellyPulse.Storage;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace JellyPulse.ScheduledTasks;

/// <summary>
/// Daily task (Dashboard → Scheduled Tasks → JellyPulse): precomputes everyone's "For You" page so it opens instantly,
/// and removes data of deleted users. New users need nothing: they are picked up automatically.
/// </summary>
public class RefreshRecommendationsTask : IScheduledTask
{
    private readonly IUserManager _userManager;
    private readonly RecommendationService _recommendations;
    private readonly ItemFeatureCache _features;
    private readonly IFeedbackStore _store;
    private readonly ILogger<RefreshRecommendationsTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RefreshRecommendationsTask"/> class.
    /// </summary>
    /// <param name="userManager">User manager.</param>
    /// <param name="recommendations">Recommendation service.</param>
    /// <param name="features">Feature cache.</param>
    /// <param name="store">Feedback store.</param>
    /// <param name="logger">Logger.</param>
    public RefreshRecommendationsTask(IUserManager userManager, RecommendationService recommendations, ItemFeatureCache features, IFeedbackStore store, ILogger<RefreshRecommendationsTask> logger)
    {
        _userManager = userManager;
        _recommendations = recommendations;
        _features = features;
        _store = store;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Refresh \"For You\" recommendations";

    /// <inheritdoc />
    public string Key => "JellyPulseRefreshRecommendations";

    /// <inheritdoc />
    public string Description => "Recomputes the JellyPulse recommendations of every user and cleans data of deleted users.";

    /// <inheritdoc />
    public string Category => "JellyPulse";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Metadata may have changed a lot since the last run (new scans, edited genres…).
        _features.Clear();

        var users = _userManager.GetUsers().ToList();
        var known = new HashSet<Guid>(users.Select(u => u.Id));
        foreach (var orphan in _store.GetKnownUsers().Where(id => !known.Contains(id)))
        {
            _logger.LogInformation("JellyPulse: removing feedback of deleted user {UserId}", orphan);
            _store.Delete(orphan);
        }

        for (var i = 0; i < users.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var model = await _recommendations.GetModelAsync(users[i], true, cancellationToken).ConfigureAwait(false);
                _logger.LogDebug("JellyPulse: {User} refreshed in {Ms} ms", users[i].Username, model.ElapsedMs);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "JellyPulse: failed to refresh recommendations of {User}", users[i].Username);
            }

            progress.Report(100.0 * (i + 1) / Math.Max(1, users.Count));
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(4).Ticks
        };
    }
}
