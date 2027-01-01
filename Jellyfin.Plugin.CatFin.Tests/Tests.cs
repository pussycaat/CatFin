using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin;
using Jellyfin.Plugin.CatFin.Configuration;
using Jellyfin.Plugin.CatFin.Messengers;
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
    public void Manual_check_skips_the_quiet_time_but_not_the_metadata()
    {
        MediaEntry ready = Episode("A", 1, 1), unidentified = Episode("B", 1, 1, identified: false);
        var state = Tracker.Adopt([Movie("M")]);
        var group = Assert.Single(Tracker.Update(state, [ready, unidentified], _start, TimeSpan.Zero, _wait));
        Assert.Equal(ready, Assert.Single(group.Items));
    }

    [Fact]
    public void Excluded_library_is_not_news_even_when_switched_on_later()
    {
        MediaEntry old = Movie("Old"), hidden = Movie("New");
        var state = Tracker.Adopt([old]);
        Assert.Empty(Update(state, [old, hidden with { Excluded = true }], 0));
        Assert.Empty(state.Pending);
        Assert.Empty(Update(state, [old, hidden], 1000));
        Assert.Empty(state.Pending);
    }

    [Fact]
    public void Film_of_an_excluded_library_is_news_in_another_one()
    {
        var hidden = Movie("New") with { Excluded = true };
        var state = Tracker.Adopt([Movie("Old")]);
        Update(state, [hidden], 0);
        MediaEntry[] library = [hidden, Movie("New")];
        Update(state, library, 20);
        Assert.Equal(library[1], Assert.Single(Assert.Single(Update(state, library, 35)).Items));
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

public class TextTests
{
    internal static readonly News Sample = new()
    {
        Title = "🎬 New film", Headline = "Tom & <Jerry> *2* (2020)", Lines = ["Season 1: episode_1"],
        Overview = "One\r\ntwo \"three\" @all", LinkText = "Open", LinkUrl = "https://jf.example.com/web/#/details?id=1&x=2",
        Poster = [1, 2, 3], PosterUrl = "https://jf.example.com/CatFin/Poster/1.jpeg"
    };

    [Theory]
    [InlineData(new[] { 1, 2, 3, 5 }, "1–3, 5")]
    [InlineData(new[] { 4, 3, 3 }, "3–4")]
    [InlineData(new[] { 7 }, "7")]
    public void Ranges_are_joined(int[] numbers, string expected) => Assert.Equal(expected, NewsBuilder.Ranges(numbers));

    [Fact]
    public void Html_is_escaped()
        => Assert.Equal(
            "🎬 New film\n<b>Tom &amp; &lt;Jerry&gt; *2* (2020)</b>\nSeason 1: episode_1\n\nOne two &quot;three&quot; @all"
            + "\n\n<a href=\"https://jf.example.com/web/#/details?id=1&amp;x=2\">Open</a>",
            Text.Html(Sample, 1024));

    [Fact]
    public void Slack_is_escaped()
        => Assert.Contains("*Tom &amp; &lt;Jerry&gt; ∗2∗ (2020)*", Text.Slack(Sample, 3000), StringComparison.Ordinal);

    [Fact]
    public void Markdown_is_escaped_and_wakes_nobody_up()
        => Assert.Equal("Season 1: episode\\_1\n\nOne two \"three\" @\u200ball", Text.Body(Sample, Text.EscapeMarkdown));

    [Fact]
    public void Single_episode()
    {
        var news = new NewsBuilder("en").Episode(TrackerTests.Episode("Show", 2, 8));
        Assert.Equal("📺 New episode\nShow\nSeason 2: episode 8\n“Name 8”", Text.Plain(news, 1000));
    }

    [Fact]
    public void Specials_and_double_episodes()
    {
        NewsGroup group = new([TrackerTests.Episode("Show", 0, 1), TrackerTests.Episode("Show", 1, 1) with { NumberEnd = 2 }], true);
        Assert.Equal(
            "🆕 Новый сериал\nShow (2005)\nСпецвыпуски: серия 1\nСезон 1: серии 1–2",
            Text.Plain(new NewsBuilder("ru").Series(group, 2005), 1000));
    }

    [Theory]
    [InlineData('ж')]
    [InlineData('&')]
    public void Worst_case_fits_under_a_photo(char letter)
    {
        var items = Enumerable.Range(1, 30).SelectMany(season => Enumerable.Range(1, 3)
            .Select(n => TrackerTests.Episode(new string('я', 300), season, n * 2))).ToList();
        var news = new NewsBuilder("ru").Series(new NewsGroup(items, true), 2005) with
        {
            Overview = new string(letter, 5000), LinkUrl = "https://jellyfin.example.com/web/#/details?id=" + new string('0', 32)
        };
        Assert.InRange(Text.Html(news, 1024).Length, 1, 1024);
        Assert.EndsWith("</a>", Text.Html(news, 1024), StringComparison.Ordinal);
    }
}

public class WebClientTests
{
    [Fact]
    public void Script_is_added_to_the_page_only()
    {
        Assert.Matches("^<html><head><script defer src=\"\\.\\./CatFin/Button\\.js\\?v=[0-9.]+\"></script></head><body></body></html>$",
            WebClient.Insert("<html><head></head><body></body></html>"));
        Assert.Equal("something else", WebClient.Insert("something else"));
    }
}

public class SettingsTests
{
    [Fact]
    public void Settings_of_the_first_version_become_a_destination()
    {
        var config = new PluginConfiguration { BotToken = "t", ChatId = "c", ThreadId = "7" };
        Assert.True(config.MoveOldSettings());
        var destination = Assert.Single(config.Destinations);
        Assert.Equal(("telegram", "t", "c", "7", true), (destination.Type, destination.Token, destination.Target, destination.ThreadId, destination.Enabled));
        Assert.False(config.MoveOldSettings());
    }

    [Fact]
    public void State_survives_saving_with_its_queue()
    {
        var state = new TrackerState
        {
            Queue = [new() { Group = new([TrackerTests.Episode("A", 1, 2)], true), Since = DateTime.UtcNow, Remaining = ["x"] }]
        };
        var loaded = JsonSerializer.Deserialize<TrackerState>(JsonSerializer.Serialize(state))!;
        Assert.Equal(state.Queue[0].Group.Items[0], loaded.Queue[0].Group.Items[0]);
        Assert.Equal(["x"], loaded.Queue[0].Remaining);
    }

    [Fact]
    public void State_of_the_first_version_is_read()
        => Assert.Empty(JsonSerializer.Deserialize<TrackerState>("""{"Ids":[],"Keys":["k"],"Pending":{}}""")!.Queue);
}

public class MessengerTests
{
    private sealed class Server(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(string Method, string Url, string Body, string? Authorization)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, body, request.Headers.Authorization?.ToString()));
            var (code, text) = answer(request);
            return new HttpResponseMessage(code) { Content = new StringContent(text) };
        }
    }

    private static async Task<Server> Send(
        Func<Api, IMessenger> create, Destination destination, News? news = null, string answer = "{}")
    {
        var server = new Server(_ => (HttpStatusCode.OK, answer));
        using var api = new Api(server);
        await create(api).SendAsync(destination, news ?? TextTests.Sample, CancellationToken.None);
        return server;
    }

    [Fact]
    public async Task Telegram_sends_a_photo_or_text()
    {
        Destination destination = new() { Token = "1:T", Target = "-100", ThreadId = "5" };
        var photo = Assert.Single((await Send(api => new Telegram(api), destination)).Requests);
        Assert.Equal("https://api.telegram.org/bot1:T/sendPhoto", photo.Url);
        Assert.Contains("name=caption", photo.Body, StringComparison.Ordinal);
        Assert.Contains("name=message_thread_id", photo.Body, StringComparison.Ordinal);
        var text = Assert.Single((await Send(api => new Telegram(api), destination, TextTests.Sample.WithoutPoster())).Requests);
        Assert.EndsWith("/sendMessage", text.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Discord_attaches_the_poster_and_keeps_the_query()
    {
        var request = Assert.Single((await Send(
            api => new Discord(api), new() { Url = "https://discord.com/api/webhooks/1/x", ThreadId = "9" })).Requests);
        Assert.Equal("https://discord.com/api/webhooks/1/x?wait=true&thread_id=9", request.Url);
        Assert.Contains("attachment://poster.jpg", request.Body, StringComparison.Ordinal);
        Assert.Contains("\"allowed_mentions\":{\"parse\":[]}", request.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("slack", "/blocks/0/accessory/image_url")]
    [InlineData("mattermost", "/attachments/0/image_url")]
    [InlineData("rocketchat", "/attachments/0/image_url")]
    [InlineData("teams", "/attachments/0/content/body/2/url")]
    [InlineData("googlechat", "/cardsV2/0/card/sections/0/widgets/0/image/imageUrl")]
    public async Task Webhooks_link_to_the_poster(string type, string path)
    {
        IMessenger Create(Api api) => new IMessenger[] { new Slack(api), new MattermostAndRocketChat(api), new Teams(api), new GoogleChat(api) }
            .Single(messenger => messenger.Types.Contains(type));

        Destination destination = new() { Type = type, Url = "https://hook.example.com/a?key=b" };
        var request = Assert.Single((await Send(Create, destination, answer: "ok")).Requests);
        Assert.Equal("https://hook.example.com/a?key=b", request.Url);
        JsonNode? node = JsonNode.Parse(request.Body);
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            node = int.TryParse(part, out var index) ? node![index] : node![part];
        }

        Assert.Equal(TextTests.Sample.PosterUrl, node!.ToString());
        var plain = Assert.Single((await Send(Create, destination, TextTests.Sample.WithoutPoster())).Requests);
        Assert.DoesNotContain(".jpeg", plain.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Matrix_uploads_the_poster_first()
    {
        var requests = (await Send(
            api => new Matrix(api),
            new() { Url = "https://matrix.example.com/", Token = "T", Target = "!r:example.com" },
            answer: """{"content_uri":"mxc://x/y"}""")).Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal("https://matrix.example.com/_matrix/media/v3/upload?filename=poster.jpg", requests[0].Url);
        Assert.StartsWith("https://matrix.example.com/_matrix/client/v3/rooms/%21r%3Aexample.com/send/m.room.message/", requests[1].Url, StringComparison.Ordinal);
        Assert.All(requests, request => Assert.Equal("Bearer T", request.Authorization));
        var message = JsonNode.Parse(requests[1].Body)!;
        Assert.Equal(("m.image", "mxc://x/y"), (message["msgtype"]!.ToString(), message["url"]!.ToString()));
        Assert.DoesNotContain('\n', message["formatted_body"]!.ToString());
    }

    [Fact]
    public async Task Signal_splits_recipients()
    {
        var request = Assert.Single((await Send(
            api => new Signal(api), new() { Url = "http://signal:8080", Sender = "+1", Target = "+2, group.abc" })).Requests);
        Assert.Equal("http://signal:8080/v2/send", request.Url);
        var message = JsonNode.Parse(request.Body)!;
        Assert.Equal(["+2", "group.abc"], message["recipients"]!.AsArray().Select(recipient => recipient!.ToString()));
        Assert.Equal("data:image/jpeg;filename=poster.jpg;base64,AQID", message["base64_attachments"]![0]!.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"ok":false,"description":"Bad Request: no"}""", "Bad Request: no", true)]
    [InlineData(HttpStatusCode.Forbidden, """{"errcode":"M_FORBIDDEN","error":"Not in room"}""", "Not in room", false)]
    [InlineData(HttpStatusCode.BadRequest, "invalid_blocks", "invalid_blocks", true)]
    [InlineData(HttpStatusCode.BadGateway, "<html>nginx</html>", "HTTP 502", false)]
    public async Task Refusals_are_explained(HttpStatusCode code, string answer, string reason, bool aboutMessage)
    {
        using var api = new Api(new Server(_ => (code, answer)));
        var exception = await Assert.ThrowsAsync<MessengerException>(
            () => new Slack(api).SendAsync(new() { Url = "https://hook.example.com/secret" }, TextTests.Sample, CancellationToken.None));
        Assert.Equal((reason, aboutMessage), (exception.Message, exception.IsAboutMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("file:///etc/passwd")]
    public void Only_web_addresses_are_used(string url) => Assert.Throws<MessengerException>(() => Api.Address(url));
}
