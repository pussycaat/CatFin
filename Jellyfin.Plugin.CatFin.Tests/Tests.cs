using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.CatFin;
using Xunit;

namespace Jellyfin.Plugin.CatFin.Tests;

public class TrackerTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan _quiet = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan _wait = TimeSpan.FromMinutes(60);

    internal static MediaEntry Episode(string series, int season, int? number, bool identified = true) => new()
    {
        Id = Guid.NewGuid(), IsMovie = false, SeriesName = series, Season = season, Number = number,
        Name = $"Name {number}", Identified = identified
    };

    internal static MediaEntry Movie(string name, int year = 2020) => new()
    {
        Id = Guid.NewGuid(), IsMovie = true, Name = name, Year = year, Identified = true
    };

    private static List<NewsGroup> Update(TrackerState state, IEnumerable<MediaEntry> library, int minute)
        => Tracker.Update(state, library, _start.AddMinutes(minute), _quiet, _wait);

    [Fact]
    public void Existing_library_is_not_news()
    {
        MediaEntry[] library = [Episode("A", 1, 1), Movie("M")];
        Assert.Empty(Update(Tracker.Adopt(library), library, 1000));
    }

    [Fact]
    public void Episodes_are_grouped_after_the_last_one_settles()
    {
        MediaEntry old = Episode("A", 1, 1), second = Episode("A", 1, 2), third = Episode("A", 1, 3);
        var state = Tracker.Adopt([old]);
        Assert.Empty(Update(state, [old, second], 0));
        Assert.Empty(Update(state, [old, second, third], 10));
        Assert.Empty(Update(state, [old, second, third], 20));
        var group = Assert.Single(Update(state, [old, second, third], 25));
        Assert.Equal(2, group.Items.Count);
        Assert.False(group.IsNewSeries);
        foreach (var item in group.Items)
        {
            Tracker.MarkKnown(state, item);
        }

        Assert.Empty(Update(state, [old, second, third], 100));
        Assert.Empty(state.Pending);
    }

    [Fact]
    public void Unknown_series_is_new_even_when_a_name_is_a_prefix()
    {
        MediaEntry old = Episode("Lost Girl", 1, 1), fresh = Episode("Lost", 1, 1);
        var state = Tracker.Adopt([old]);
        Update(state, [old, fresh], 0);
        Assert.True(Assert.Single(Update(state, [old, fresh], 15)).IsNewSeries);
    }

    [Fact]
    public void Moved_file_with_a_new_id_is_not_news()
    {
        var old = Episode("A", 1, 1);
        var state = Tracker.Adopt([old]);
        Assert.Empty(Update(state, [old with { Id = Guid.NewGuid() }], 1000));
        Assert.Empty(state.Pending);
    }

    [Fact]
    public void Unidentified_item_waits_longer()
    {
        var state = Tracker.Adopt([Movie("M")]);
        var fresh = Episode("A", 1, 1, identified: false);
        Update(state, [fresh], 0);
        Assert.Empty(Update(state, [fresh], 59));
        Assert.Single(Update(state, [fresh], 60));
    }

    [Fact]
    public void Two_versions_of_a_film_are_one_message()
    {
        var state = Tracker.Adopt([Movie("Old")]);
        MediaEntry[] library = [Movie("New"), Movie("New")];
        Update(state, library, 0);
        Assert.Equal(2, Assert.Single(Update(state, library, 15)).Items.Count);
    }
}

public class MessageBuilderTests
{
    [Theory]
    [InlineData(new[] { 1, 2, 3, 5 }, "1–3, 5")]
    [InlineData(new[] { 4, 3, 3 }, "3–4")]
    [InlineData(new[] { 7 }, "7")]
    public void Ranges_are_joined(int[] numbers, string expected) => Assert.Equal(expected, MessageBuilder.Ranges(numbers));

    [Fact]
    public void Names_are_escaped_and_line_breaks_survive()
    {
        var text = new MessageBuilder("ru").Movie(TrackerTests.Movie("Tom & <Jerry>"), "One\r\ntwo \"three\"", null);
        Assert.Equal("🎬 Новый фильм\n<b>Tom &amp; &lt;Jerry&gt;</b> (2020)\n\nOne two &quot;three&quot;", text);
    }

    [Fact]
    public void Single_episode()
    {
        var text = new MessageBuilder("en").Episode(TrackerTests.Episode("Show", 2, 8), null, null);
        Assert.Equal("📺 New episode\n<b>Show</b>\nSeason 2: episode 8\n“Name 8”", text);
    }

    [Fact]
    public void Specials_and_double_episodes()
    {
        NewsGroup group = new([TrackerTests.Episode("Show", 0, 1), TrackerTests.Episode("Show", 1, 1) with { NumberEnd = 2 }], true);
        var text = new MessageBuilder("ru").Series(group, 2005, null, null);
        Assert.Equal("🆕 Новый сериал\n<b>Show</b> (2005)\nСпецвыпуски: серия 1\nСезон 1: серии 1–2", text);
    }

    [Fact]
    public void Worst_case_fits_under_a_photo()
    {
        var items = Enumerable.Range(1, 30).SelectMany(season => Enumerable.Range(1, 3)
            .Select(n => TrackerTests.Episode(new string('я', 300), season, n * 2))).ToList();
        var builder = new MessageBuilder("ru");
        var text = builder.Series(new NewsGroup(items, true), 2005, new string('ж', 5000), null);
        // The link adds only its visible words: Telegram counts the text without tags.
        Assert.InRange(text.Length + 20, 0, 1024);
    }
}
