using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

// Messengers that take JSON at a secret address and fetch the poster themselves.
public sealed class Slack(Api api) : IMessenger
{
    // Of a text block.
    private const int Limit = 3000;

    public IReadOnlyList<string> Types => ["slack"];

    public IReadOnlyList<string> Required => [nameof(Destination.Url)];

    public Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var section = new JsonObject
        {
            ["type"] = "section",
            ["text"] = new JsonObject { ["type"] = "mrkdwn", ["text"] = Text.Slack(news, Limit) }
        };
        if (news.PosterUrl is not null)
        {
            section["accessory"] = new JsonObject
            {
                ["type"] = "image", ["image_url"] = news.PosterUrl, ["alt_text"] = news.Headline
            };
        }

        return api.PostAsync(
            Api.Address(destination.Url),
            new JsonObject { ["text"] = $"{news.Title}: {news.Headline}", ["blocks"] = new JsonArray(section) },
            cancellationToken);
    }
}

public sealed class MattermostAndRocketChat(Api api) : IMessenger
{
    public IReadOnlyList<string> Types => ["mattermost", "rocketchat"];

    public IReadOnlyList<string> Required => [nameof(Destination.Url)];

    public Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var attachment = new JsonObject
        {
            ["fallback"] = $"{news.Title}: {news.Headline}",
            ["title"] = news.Headline,
            ["text"] = Text.Body(news, Text.EscapeMarkdown),
            ["color"] = "#00A4DC"
        };
        if (news.LinkUrl is not null)
        {
            attachment["title_link"] = news.LinkUrl;
        }

        if (news.PosterUrl is not null)
        {
            attachment["image_url"] = news.PosterUrl;
        }

        return api.PostAsync(
            Api.Address(destination.Url),
            new JsonObject { ["text"] = news.Title, ["attachments"] = new JsonArray(attachment) },
            cancellationToken);
    }
}

/// <summary>A webhook of the Workflows app in Teams.</summary>
public sealed class Teams(Api api) : IMessenger
{
    public IReadOnlyList<string> Types => ["teams"];

    public IReadOnlyList<string> Required => [nameof(Destination.Url)];

    public Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var body = new JsonArray(
            Block(news.Title),
            new JsonObject
            {
                ["type"] = "TextBlock", ["text"] = Text.EscapeMarkdown(news.Headline), ["wrap"] = true,
                ["weight"] = "Bolder", ["size"] = "Large"
            });
        if (news.PosterUrl is not null)
        {
            body.Add(new JsonObject { ["type"] = "Image", ["url"] = news.PosterUrl, ["altText"] = news.Headline, ["size"] = "Large" });
        }

        foreach (var paragraph in Text.Body(news, Text.EscapeMarkdown).Split('\n').Where(line => line.Length > 0))
        {
            body.Add(Block(paragraph));
        }

        var card = new JsonObject
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.4",
            ["body"] = body
        };
        if (news.LinkUrl is not null)
        {
            card["actions"] = new JsonArray(new JsonObject
            {
                ["type"] = "Action.OpenUrl", ["title"] = news.LinkText, ["url"] = news.LinkUrl
            });
        }

        return api.PostAsync(
            Api.Address(destination.Url),
            new JsonObject
            {
                ["type"] = "message",
                ["attachments"] = new JsonArray(new JsonObject
                {
                    ["contentType"] = "application/vnd.microsoft.card.adaptive", ["content"] = card
                })
            },
            cancellationToken);

        static JsonObject Block(string text) => new() { ["type"] = "TextBlock", ["text"] = text, ["wrap"] = true };
    }
}

public sealed class GoogleChat(Api api) : IMessenger
{
    public IReadOnlyList<string> Types => ["googlechat"];

    public IReadOnlyList<string> Required => [nameof(Destination.Url)];

    public Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var widgets = new JsonArray();
        if (news.PosterUrl is not null)
        {
            widgets.Add(new JsonObject { ["image"] = new JsonObject { ["imageUrl"] = news.PosterUrl, ["altText"] = news.Headline } });
        }

        var text = Text.Body(news, Text.EscapeHtml);
        if (text.Length > 0)
        {
            widgets.Add(new JsonObject { ["textParagraph"] = new JsonObject { ["text"] = text } });
        }

        if (news.LinkUrl is not null)
        {
            widgets.Add(new JsonObject
            {
                ["buttonList"] = new JsonObject
                {
                    ["buttons"] = new JsonArray(new JsonObject
                    {
                        ["text"] = news.LinkText,
                        ["onClick"] = new JsonObject { ["openLink"] = new JsonObject { ["url"] = news.LinkUrl } }
                    })
                }
            });
        }

        var card = new JsonObject
        {
            ["header"] = new JsonObject { ["title"] = news.Headline, ["subtitle"] = news.Title }
        };
        if (widgets.Count > 0)
        {
            card["sections"] = new JsonArray(new JsonObject { ["widgets"] = widgets });
        }

        return api.PostAsync(
            Api.Address(destination.Url),
            new JsonObject { ["cardsV2"] = new JsonArray(new JsonObject { ["cardId"] = "news", ["card"] = card }) },
            cancellationToken);
    }
}
