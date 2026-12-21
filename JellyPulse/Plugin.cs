using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using JellyPulse.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace JellyPulse;

/// <summary>
/// JellyPulse entry point: "For You" recommendations + Like / SuperLike / Dislike for every user.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Stable plugin id (must match manifest.json and build.yaml).</summary>
    public static readonly Guid PluginGuid = Guid.Parse("d1cfc0ec-acd6-4669-a251-e952d7ddce4c");

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Server paths.</param>
    /// <param name="xmlSerializer">XML serializer used for the plugin configuration.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;

        // Data lives next to the plugin configuration (…/plugins/configurations/JellyPulse/data).
        // It must NOT live in …/plugins/JellyPulse: Jellyfin treats every folder of /plugins as a plugin
        // install and may clean it up as an "older version" of JellyPulse on update.
        DataPath = Path.Combine(applicationPaths.PluginConfigurationsPath, "JellyPulse", "data");
        Directory.CreateDirectory(DataPath);
    }

    /// <summary>Gets the current plugin instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "JellyPulse";

    /// <inheritdoc />
    public override Guid Id => PluginGuid;

    /// <inheritdoc />
    public override string Description => "Unified \"For You\" page (movies + shows) with Like / SuperLike / Dislike for every user, optional Seerr discovery.";

    /// <summary>Gets the folder that stores per-user feedback.</summary>
    public string DataPath { get; }

    /// <summary>Gets the version string used for cache busting of the client script.</summary>
    public string VersionString => Version.ToString(4).ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        var ns = GetType().Namespace;
        return new[]
        {
            new PluginPageInfo
            {
                Name = "JellyPulse",
                DisplayName = "JellyPulse",
                EmbeddedResourcePath = ns + ".Configuration.configPage.html",
                EnableInMainMenu = true,
                MenuSection = "server",
                MenuIcon = "favorite"
            },
            new PluginPageInfo
            {
                Name = "JellyPulseConfigJs",
                EmbeddedResourcePath = ns + ".Configuration.configPage.js"
            }
        };
    }
}
