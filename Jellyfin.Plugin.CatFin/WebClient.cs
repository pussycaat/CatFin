using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CatFin;

/// <summary>
/// Adds the script with the button to the web client. Jellyfin has no way for a plugin to do
/// that, so the page is changed on its way to the browser; the file on the disk stays as it is.
/// </summary>
public sealed class WebClient(ILogger<WebClient> logger) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(HandleAsync);
        next(app);
    };

    /// <summary>Adds the script to the page; returns it unchanged when it looks unfamiliar.</summary>
    public static string Insert(string html)
    {
        var end = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);

        // The address is relative, as Jellyfin may be served from a subfolder.
        var version = typeof(WebClient).Assembly.GetName().Version;
        return end < 0 ? html : html.Insert(end, $"<script defer src=\"../CatFin/Button.js?v={version}\"></script>");
    }

    private static bool IsPage(HttpRequest request)
        => HttpMethods.IsGet(request.Method)
            && request.Path.Value is { } path
            && (path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase));

    private async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        if (!IsPage(context.Request))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // The whole page is needed, as plain text. A copy the browser has kept may lack the script.
        var request = context.Request.Headers;
        request.Remove("Accept-Encoding");
        request.Remove("If-None-Match");
        request.Remove("If-Modified-Since");
        request.Remove("Range");

        var response = context.Response;
        var original = response.Body;
        using var buffer = new MemoryStream();
        response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            response.Body = original;
        }

        var body = buffer.ToArray();
        if (response.StatusCode == StatusCodes.Status200OK
            && response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
            && response.Headers.ContentEncoding.Count == 0)
        {
            var html = Encoding.UTF8.GetString(body);
            var changed = Insert(html);
            if (ReferenceEquals(changed, html))
            {
                logger.LogWarning("The page of the web client looks unfamiliar, the button is not added");
            }
            else
            {
                body = Encoding.UTF8.GetBytes(changed);
                response.Headers.Remove("ETag");
                response.Headers.Remove("Last-Modified");
                response.Headers.CacheControl = "no-cache";
                response.ContentLength = body.Length;
            }
        }

        if (body.Length > 0)
        {
            await original.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
