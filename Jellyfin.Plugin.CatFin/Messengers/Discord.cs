using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

public sealed class Discord(Api api) : IMessenger
{
    public IReadOnlyList<string> Types => ["discord"];

    public IReadOnlyList<string> Required => [nameof(Destination.Url)];

    public async Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var embed = new JsonObject
        {
            ["author"] = new JsonObject { ["name"] = news.Title },
            ["title"] = Text.EscapeMarkdown(news.Headline),
            ["description"] = Text.Body(news, Text.EscapeMarkdown),
            ["color"] = 0x00A4DC
        };
        if (news.LinkUrl is not null)
        {
            embed["url"] = news.LinkUrl;
        }

        if (news.Poster is not null)
        {
            embed["image"] = new JsonObject { ["url"] = "attachment://poster.jpg" };
        }

        var payload = new JsonObject
        {
            ["embeds"] = new JsonArray(embed),
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() }
        };
        using var form = Api.Form([new("payload_json", payload.ToJsonString())]);
        if (news.Poster is not null)
        {
            form.Add(Api.Jpeg(news.Poster), "files[0]", "poster.jpg");
        }

        // Without "wait" Discord answers before it has looked at the message.
        var url = Api.WithQuery(destination.Url, "wait", "true");
        if (!string.IsNullOrWhiteSpace(destination.ThreadId))
        {
            url = Api.WithQuery(url.AbsoluteUri, "thread_id", destination.ThreadId.Trim());
        }

        await api.SendAsync(HttpMethod.Post, url, form, cancellationToken).ConfigureAwait(false);
    }
}
