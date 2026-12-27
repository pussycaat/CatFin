using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

/// <summary>Rooms without encryption.</summary>
public sealed class Matrix(Api api) : IMessenger
{
    private const int Limit = 10000;

    public IReadOnlyList<string> Types => ["matrix"];

    public IReadOnlyList<string> Required
        => [nameof(Destination.Url), nameof(Destination.Token), nameof(Destination.Target)];

    public async Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var server = destination.Url.Trim().TrimEnd('/');
        var message = new JsonObject
        {
            ["msgtype"] = "m.text",
            ["body"] = Text.Plain(news, Limit),
            ["format"] = "org.matrix.custom.html",
            ["formatted_body"] = Text.Html(news, Limit).Replace("\n", "<br>", StringComparison.Ordinal)
        };
        if (news.Poster is not null)
        {
            var uploaded = await api.SendAsync(
                HttpMethod.Post,
                Api.Address(server + "/_matrix/media/v3/upload?filename=poster.jpg"),
                Api.Jpeg(news.Poster),
                cancellationToken,
                Authorize).ConfigureAwait(false);

            // With "filename" the body is a caption.
            message["msgtype"] = "m.image";
            message["filename"] = "poster.jpg";
            message["url"] = uploaded?["content_uri"]?.GetValue<string>();
            message["info"] = new JsonObject { ["mimetype"] = "image/jpeg", ["size"] = news.Poster.Length };
        }

        var room = Uri.EscapeDataString(destination.Target.Trim());
        await api.SendAsync(
            HttpMethod.Put,
            Api.Address($"{server}/_matrix/client/v3/rooms/{room}/send/m.room.message/{Guid.NewGuid():N}"),
            Api.JsonContent(message),
            cancellationToken,
            Authorize).ConfigureAwait(false);

        void Authorize(HttpRequestMessage request) => request.Headers.Authorization = new("Bearer", destination.Token.Trim());
    }
}
