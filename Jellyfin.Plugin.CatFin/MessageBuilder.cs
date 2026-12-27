using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Builds the text of a message in the HTML subset Telegram understands.</summary>
public sealed class MessageBuilder(string language)
{
    // Telegram allows 1024 characters under a photo. The rest is for the link.
    private const int CaptionLimit = 980;
    private const int OverviewLimit = 700;
    private const int NameLimit = 100;
    private const int MaxSeasonLines = 8;
    private const int MaxNames = 5;

    private readonly bool _ru = language != "en";

    public string Movie(MediaEntry movie, string? overview, string? link)
        => Compose(T("🎬 Новый фильм", "🎬 New film"), [Bold(movie.Name, movie.Year)], overview, link);

    public string Episode(MediaEntry episode, string? overview, string? link)
    {
        List<string> lines = [Bold(episode.SeriesName, null), .. SeasonLines([episode])];
        if (episode.Number is not null && episode.Name.Length > 0)
        {
            lines.Add(T("«", "“") + Escape(Shorten(episode.Name, NameLimit)) + T("»", "”"));
        }

        return Compose(T("📺 Новая серия", "📺 New episode"), lines, overview, link);
    }

    public string Series(NewsGroup group, int? year, string? overview, string? link)
        => Compose(
            group.IsNewSeries ? T("🆕 Новый сериал", "🆕 New series") : T("📺 Новые серии", "📺 New episodes"),
            [Bold(group.Items[0].SeriesName, group.IsNewSeries ? year : null), .. SeasonLines(group.Items)],
            overview,
            link);

    /// <summary>[1, 2, 3, 5] becomes "1–3, 5".</summary>
    public static string Ranges(IEnumerable<int> numbers)
    {
        var parts = new List<(int First, int Last)>();
        foreach (var number in numbers.Distinct().Order())
        {
            if (parts.Count > 0 && parts[^1].Last + 1 == number)
            {
                parts[^1] = (parts[^1].First, number);
            }
            else
            {
                parts.Add((number, number));
            }
        }

        return string.Join(", ", parts.Select(part => part.First == part.Last
            ? part.First.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{part.First}–{part.Last}")));
    }

    private static string Escape(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);

    private static string Shorten(string text, int limit)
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

    private static string Compose(string title, IEnumerable<string> lines, string? overview, string? link)
    {
        var text = title + "\n" + string.Join('\n', lines);
        var limit = Math.Min(OverviewLimit, CaptionLimit - text.Length);
        if (!string.IsNullOrWhiteSpace(overview) && limit >= 100)
        {
            text += "\n\n" + Escape(Shorten(overview, limit));
        }

        return link is null ? text : text + "\n\n" + link;
    }

    public string Link(string url)
        => $"<a href=\"{Escape(url)}\">{T("Открыть в Jellyfin", "Open in Jellyfin")}</a>";

    private string Bold(string name, int? year)
        => $"<b>{Escape(Shorten(name.Length > 0 ? name : Untitled, NameLimit))}</b>"
            + (year is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" ({year})"));

    private string Untitled => T("Без названия", "Untitled");

    private List<string> SeasonLines(IReadOnlyList<MediaEntry> episodes)
    {
        var lines = new List<string>();
        foreach (var season in episodes.GroupBy(episode => episode.Season).OrderBy(group => group.Key ?? int.MaxValue))
        {
            var numbers = season.Where(episode => episode.Number is not null)
                .SelectMany(episode => Enumerable.Range(
                    episode.Number!.Value,
                    Math.Clamp((episode.NumberEnd ?? episode.Number.Value) - episode.Number.Value, 0, 1000) + 1))
                .Distinct().ToList();
            var parts = new List<string>();
            if (numbers.Count > 0)
            {
                parts.Add((numbers.Count == 1 ? T("серия ", "episode ") : T("серии ", "episodes ")) + Ranges(numbers));
            }

            var names = season.Where(episode => episode.Number is null)
                .Select(episode => Escape(Shorten(episode.Name.Length > 0 ? episode.Name : Untitled, 40))).ToList();
            parts.AddRange(names.Take(MaxNames));
            if (names.Count > MaxNames)
            {
                parts.Add(T("и ещё ", "and more: ") + (names.Count - MaxNames).ToString(CultureInfo.InvariantCulture));
            }

            var label = season.Key switch
            {
                null => T("Без сезона", "No season"),
                0 => T("Спецвыпуски", "Specials"),
                _ => T("Сезон ", "Season ") + season.Key.Value.ToString(CultureInfo.InvariantCulture)
            };
            lines.Add(label + ": " + string.Join(", ", parts));
        }

        // A whole long-running series at once must still fit under the poster.
        if (lines.Count > MaxSeasonLines)
        {
            var rest = lines.Count - (MaxSeasonLines - 1);
            lines = [.. lines.Take(MaxSeasonLines - 1), T("…и ещё сезонов: ", "…and more seasons: ") + rest.ToString(CultureInfo.InvariantCulture)];
        }

        return lines;
    }

    private string T(string ru, string en) => _ru ? ru : en;
}
