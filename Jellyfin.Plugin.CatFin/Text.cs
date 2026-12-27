using System;
using System.Linq;
using System.Text;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Writes a message in the markup of a messenger.</summary>
public static class Text
{
    private const int OverviewLimit = 700;

    /// <summary>The subset of HTML that Telegram and Matrix understand.</summary>
    public static string Html(News news, int limit)
        => Compose(
            news,
            limit,
            EscapeHtml,
            name => $"<b>{EscapeHtml(name)}</b>",
            (text, url) => $"<a href=\"{EscapeHtml(url)}\">{EscapeHtml(text)}</a>");

    /// <summary>For messengers without markup.</summary>
    public static string Plain(News news, int limit)
        => Compose(news, limit, text => text, name => name, (text, url) => $"{text}: {url}");

    /// <summary>The markup of Slack.</summary>
    public static string Slack(News news, int limit)
        => Compose(
            news,
            limit,
            EscapeSlack,
            // An asterisk inside bold text cannot be escaped.
            name => $"*{EscapeSlack(name).Replace('*', '∗')}*",
            (text, url) => $"<{EscapeSlack(url)}|{EscapeSlack(text)}>");

    /// <summary>Season lines and the description, for cards that show the rest separately.</summary>
    public static string Body(News news, Func<string, string> escape)
    {
        var text = string.Join('\n', news.Lines.Select(escape));
        if (string.IsNullOrWhiteSpace(news.Overview))
        {
            return text;
        }

        return (text.Length > 0 ? text + "\n\n" : text) + escape(Shorten(news.Overview, OverviewLimit));
    }

    public static string EscapeHtml(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);

    /// <summary>Discord, Mattermost and Rocket.Chat.</summary>
    public static string EscapeMarkdown(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            if (@"\*_~`|<>#[]".Contains(letter, StringComparison.Ordinal))
            {
                result.Append('\\');
            }

            result.Append(letter);
            if (letter == '@')
            {
                // A zero-width space, so that "@all" in a name does not wake everybody up.
                result.Append('\u200b');
            }
        }

        return result.ToString();
    }

    /// <summary>Puts the text on one line and cuts it at a word.</summary>
    public static string Shorten(string text, int limit)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= limit)
        {
            return text;
        }

        // Never cut a surrogate pair in half.
        var end = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        var space = text.LastIndexOf(' ', end - 1);
        return text[..(space > limit / 2 ? space : end)].TrimEnd(' ', '.', ',', ';', ':') + "…";
    }

    private static string EscapeSlack(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Compose(
        News news, int limit, Func<string, string> escape, Func<string, string> bold, Func<string, string, string> link)
    {
        var head = escape(news.Title) + "\n" + bold(news.Headline) + string.Concat(news.Lines.Select(line => "\n" + escape(line)));
        var tail = news.LinkUrl is null ? string.Empty : "\n\n" + link(news.LinkText, news.LinkUrl);

        // The description takes only the room that is left. The rest is for the line breaks and "…".
        var room = Math.Min(OverviewLimit, limit - head.Length - tail.Length - 10);
        if (!string.IsNullOrWhiteSpace(news.Overview) && room >= 100)
        {
            var overview = escape(Shorten(news.Overview, room));
            if (head.Length + overview.Length + tail.Length + 2 > limit)
            {
                // Escaping has made it longer.
                overview = escape(Shorten(news.Overview, room / 2));
            }

            if (head.Length + overview.Length + tail.Length + 2 <= limit)
            {
                head += "\n\n" + overview;
            }
        }

        return head + tail;
    }
}
