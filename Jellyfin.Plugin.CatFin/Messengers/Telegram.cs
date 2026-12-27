using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

public sealed class Telegram(Api api) : IMessenger
{
    // Under a photo.
    private const int Limit = 1024;

    public IReadOnlyList<string> Types => ["telegram"];

    public IReadOnlyList<string> Required => [nameof(Destination.Token), nameof(Destination.Target)];

    public async Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, string>
        {
            ["chat_id"] = destination.Target.Trim(),
            ["parse_mode"] = "HTML",
            [news.Poster is null ? "text" : "caption"] = Text.Html(news, Limit)
        };
        if (!string.IsNullOrWhiteSpace(destination.ThreadId))
        {
            fields["message_thread_id"] = destination.ThreadId.Trim();
        }

        if (news.Poster is null)
        {
            fields["link_preview_options"] = "{\"is_disabled\":true}";
        }

        using var form = Api.Form(fields);
        if (news.Poster is not null)
        {
            form.Add(Api.Jpeg(news.Poster), "photo", "poster.jpg");
        }

        var method = news.Poster is null ? "sendMessage" : "sendPhoto";
        await api.SendAsync(
            HttpMethod.Post,
            Api.Address($"https://api.telegram.org/bot{destination.Token.Trim()}/{method}"),
            form,
            cancellationToken).ConfigureAwait(false);
    }
}
