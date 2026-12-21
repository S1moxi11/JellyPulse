using JellyPulse.Services;
using JellyPulse.Storage;
using JellyPulse.Web;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace JellyPulse;

/// <summary>
/// Registers JellyPulse services in Jellyfin's DI container (discovered automatically by the server).
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<JsonFeedbackStore>();
        serviceCollection.AddSingleton<IFeedbackStore>(sp => sp.GetRequiredService<JsonFeedbackStore>());
        serviceCollection.AddSingleton<ItemFeatureCache>();
        serviceCollection.AddSingleton<SeerrClient>();
        serviceCollection.AddSingleton<RecommendationService>();
        serviceCollection.AddSingleton<InjectionDiagnostics>();
        serviceCollection.AddSingleton<PendingRatingTracker>();
        serviceCollection.AddHostedService<LibraryEventsService>();
        serviceCollection.AddTransient<IStartupFilter, ScriptInjectionStartupFilter>();
    }
}
