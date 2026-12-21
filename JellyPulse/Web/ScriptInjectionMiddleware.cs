using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace JellyPulse.Web;

/// <summary>
/// Adds the JellyPulse &lt;script&gt; / &lt;link&gt; tags to the web client's index.html <b>in memory</b>, on the fly.
/// Nothing is written to the jellyfin-web folder, so it works with read-only Docker images and survives server updates.
/// </summary>
public sealed class ScriptInjectionMiddleware
{
    private const string Marker = "data-jellypulse";

    private readonly RequestDelegate _next;
    private readonly InjectionDiagnostics _diagnostics;
    private readonly ILogger<ScriptInjectionMiddleware> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScriptInjectionMiddleware"/> class.
    /// </summary>
    /// <param name="next">Next middleware.</param>
    /// <param name="diagnostics">Diagnostics.</param>
    /// <param name="logger">Logger.</param>
    public ScriptInjectionMiddleware(RequestDelegate next, InjectionDiagnostics diagnostics, ILogger<ScriptInjectionMiddleware> logger)
    {
        _next = next;
        _diagnostics = diagnostics;
        _logger = logger;
    }

    /// <summary>Processes a request.</summary>
    /// <param name="context">HTTP context.</param>
    /// <returns>A task.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        var prefix = GetIndexPrefix(context.Request);
        if (prefix is null || Plugin.Instance?.Configuration.EnableScriptInjection != true)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // We need the plain, complete file: no compression, no 304.
        context.Request.Headers.AcceptEncoding = default;
        context.Request.Headers.IfNoneMatch = default;
        context.Request.Headers.IfModifiedSince = default;

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        buffer.Position = 0;
        var isHtml = context.Response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true;
        if (context.Response.StatusCode != StatusCodes.Status200OK || !isHtml || context.Response.Headers.ContentEncoding.Count > 0)
        {
            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var html = Encoding.UTF8.GetString(buffer.ToArray());
        if (!html.Contains(Marker, StringComparison.Ordinal))
        {
            var version = Uri.EscapeDataString(Plugin.Instance.VersionString);
            var tags = $"<link rel=\"stylesheet\" {Marker} href=\"{prefix}JellyPulse/ClientStyle?v={version}\">"
                       + $"<script {Marker} defer src=\"{prefix}JellyPulse/ClientScript?v={version}\"></script>";
            var idx = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                html = html.Insert(idx, tags);
                _diagnostics.Injected();
            }
            else
            {
                _diagnostics.Failed("index.html has no </body> tag");
                _logger.LogWarning("JellyPulse: index.html has no </body> tag, script not injected");
            }
        }

        var bytes = Encoding.UTF8.GetBytes(html);
        context.Response.Headers.ETag = default;
        context.Response.Headers.LastModified = default;
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.ContentLength = bytes.Length;
        await originalBody.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the URL prefix ("/" or "/jellyfin/") when the request targets the web client index, otherwise null.
    /// Handles a configured base URL because this middleware runs before Jellyfin's base-URL mapping.
    /// </summary>
    /// <param name="request">Request.</param>
    /// <returns>Prefix or null.</returns>
    private static string? GetIndexPrefix(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method))
        {
            return null;
        }

        var path = (request.PathBase + request.Path).Value ?? string.Empty;
        foreach (var suffix in new[] { "/web/index.html", "/web/" })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return path[..^(suffix.Length - 1)];
            }
        }

        return null;
    }
}

/// <summary>
/// Registers <see cref="ScriptInjectionMiddleware"/> in front of Jellyfin's pipeline (before static files).
/// </summary>
public sealed class ScriptInjectionStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.UseMiddleware<ScriptInjectionMiddleware>();
            next(app);
        };
}
