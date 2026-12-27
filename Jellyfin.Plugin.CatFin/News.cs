using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.CatFin;

/// <summary>A message, not yet in the format of any messenger.</summary>
public sealed record News
{
    public required string Title { get; init; }

    /// <summary>Name of the film or series, with the year when it matters.</summary>
    public required string Headline { get; init; }

    public IReadOnlyList<string> Lines { get; init; } = [];

    public string? Overview { get; init; }

    public string? LinkUrl { get; init; }

    public required string LinkText { get; init; }

    public byte[]? Poster { get; init; }

    /// <summary>Address of the same poster, for messengers that fetch it themselves.</summary>
    public string? PosterUrl { get; init; }

    public bool HasPoster => Poster is not null || PosterUrl is not null;

    public News WithoutPoster() => this with { Poster = null, PosterUrl = null };
}

/// <summary>Puts into words what has been added.</summary>
public sealed class NewsBuilder(string language)
{
    private const int NameLimit = 100;
    private const int MaxSeasonLines = 8;
    private const int MaxNames = 5;

    private readonly bool _ru = language != "en";

    private string Untitled => T("Без названия", "Untitled");

    public News Movie(MediaEntry movie) => new()
    {
        Title = T("🎬 Новый фильм", "🎬 New film"),
        Headline = Headline(movie.Name, movie.Year),
        LinkText = LinkText
    };

    public News Episode(MediaEntry episode)
    {
        var lines = SeasonLines([episode]);
        if (episode.Number is not null && episode.Name.Length > 0)
        {
            lines.Add(T("«", "“") + Text.Shorten(episode.Name, NameLimit) + T("»", "”"));
        }

        return new()
        {
            Title = T("📺 Новая серия", "📺 New episode"),
            Headline = Headline(episode.SeriesName, null),
            Lines = lines,
            LinkText = LinkText
        };
    }

    public News Series(NewsGroup group, int? year) => new()
    {
        Title = group.IsNewSeries ? T("🆕 Новый сериал", "🆕 New series") : T("📺 Новые серии", "📺 New episodes"),
        Headline = Headline(group.Items[0].SeriesName, group.IsNewSeries ? year : null),
        Lines = SeasonLines(group.Items),
        LinkText = LinkText
    };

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

    private string LinkText => T("Открыть в Jellyfin", "Open in Jellyfin");

    private string Headline(string name, int? year)
        => Text.Shorten(name.Length > 0 ? name : Untitled, NameLimit)
            + (year is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" ({year})"));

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
                .Select(episode => Text.Shorten(episode.Name.Length > 0 ? episode.Name : Untitled, 40)).ToList();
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
