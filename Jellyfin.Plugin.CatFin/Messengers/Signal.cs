using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

/// <summary>Through signal-cli-rest-api: Signal has no API of its own.</summary>
public sealed class Signal(Api api) : IMessenger
{
    private const int Limit = 2000;

    public IReadOnlyList<string> Types => ["signal"];

    public IReadOnlyList<string> Required
        => [nameof(Destination.Url), nameof(Destination.Sender), nameof(Destination.Target)];

    public Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var recipients = destination.Target.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        var message = new JsonObject
        {
            ["number"] = destination.Sender.Trim(),
            ["recipients"] = new JsonArray([.. recipients.Select(recipient => (JsonNode)recipient)]),
            ["message"] = Text.Plain(news, Limit)
        };
        if (news.Poster is not null)
        {
            message["base64_attachments"] = new JsonArray(
                "data:image/jpeg;filename=poster.jpg;base64," + Convert.ToBase64String(news.Poster));
        }

        return api.PostAsync(Api.Address(destination.Url.Trim().TrimEnd('/') + "/v2/send"), message, cancellationToken);
    }
}
