using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Telegram refused a message. The text is Telegram's own and holds no token.</summary>
public sealed class TelegramException(HttpStatusCode code, string message) : Exception(message)
{
    public HttpStatusCode Code => code;
}

public sealed class TelegramClient : IDisposable
{
    // Not from IHttpClientFactory: its clients log request addresses, and the address
    // of a Telegram request holds the bot token.
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public async Task SendAsync(PluginConfiguration config, string text, byte[]? photo, CancellationToken cancellationToken)
    {
        if (photo is not null)
        {
            try
            {
                await PostAsync(config, "sendPhoto", "caption", text, photo, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (TelegramException exception) when (exception.Code == HttpStatusCode.BadRequest)
            {
                // Something about the picture; if it is not, the text below fails too.
            }
        }

        await PostAsync(config, "sendMessage", "text", text, null, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _http.Dispose();

    private async Task PostAsync(
        PluginConfiguration config, string method, string textField, string text, byte[]? photo, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(config.ChatId.Trim()), "chat_id" },
            { new StringContent("HTML"), "parse_mode" },
            { new StringContent(text), textField }
        };
        if (!string.IsNullOrWhiteSpace(config.ThreadId))
        {
            form.Add(new StringContent(config.ThreadId.Trim()), "message_thread_id");
        }

        if (photo is null)
        {
            form.Add(new StringContent("{\"is_disabled\":true}"), "link_preview_options");
        }
        else
        {
            form.Add(new ByteArrayContent(photo), "photo", "poster.jpg");
        }

        var url = $"https://api.telegram.org/bot{config.BotToken.Trim()}/{method}";
        using var response = await _http.PostAsync(new Uri(url), form, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        throw new TelegramException(response.StatusCode, Description(body) ?? $"HTTP {(int)response.StatusCode}");
    }

    private static string? Description(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("description", out var text) ? text.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
