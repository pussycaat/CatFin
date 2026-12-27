using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.CatFin.Messengers;

/// <summary>HTTP requests to messengers.</summary>
public sealed class Api : IDisposable
{
    // Not from IHttpClientFactory: its clients log request addresses, and the address of a
    // webhook or of a Telegram request is a secret.
    private readonly HttpClient _http;

    public Api()
        : this(new HttpClientHandler { AllowAutoRedirect = false })
    {
    }

    /// <summary>For tests.</summary>
    public Api(HttpMessageHandler handler)
        => _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };

    public static MultipartFormDataContent Form(IEnumerable<KeyValuePair<string, string>> fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return form;
    }

    public static ByteArrayContent Jpeg(byte[] image)
    {
        var content = new ByteArrayContent(image);
        content.Headers.ContentType = new("image/jpeg");
        return content;
    }

    public static Uri Address(string url)
        => Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? uri
            : throw new MessengerException(HttpStatusCode.NotFound, "The address in the settings is not valid");

    public static Uri WithQuery(string url, string name, string value)
    {
        var address = Address(url);
        var separator = address.Query.Length > 0 ? '&' : '?';
        return new Uri(address.AbsoluteUri + separator + name + "=" + Uri.EscapeDataString(value));
    }

    public Task<JsonNode?> PostAsync(Uri url, JsonNode body, CancellationToken cancellationToken, Action<HttpRequestMessage>? prepare = null)
        => SendAsync(HttpMethod.Post, url, JsonContent(body), cancellationToken, prepare);

    /// <summary>Sends a request and returns the answer when it is JSON.</summary>
    public async Task<JsonNode?> SendAsync(
        HttpMethod method, Uri url, HttpContent? content, CancellationToken cancellationToken, Action<HttpRequestMessage>? prepare = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        prepare?.Invoke(request);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var json = Parse(body);
        if (!response.IsSuccessStatusCode)
        {
            throw new MessengerException(response.StatusCode, Reason(json, body) ?? $"HTTP {(int)response.StatusCode}");
        }

        return json;
    }

    public void Dispose() => _http.Dispose();

    // A StringContent sets the length; some webhooks do not take chunked requests.
    public static StringContent JsonContent(JsonNode body)
        => new(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");

    private static JsonNode? Parse(string body)
    {
        try
        {
            return body.Length == 0 ? null : JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Reason(JsonNode? json, string body)
    {
        if (json is JsonObject answer)
        {
            foreach (var name in new[] { "description", "message", "error" })
            {
                if (answer[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0)
                {
                    return text;
                }
            }

            return answer["error"] is JsonObject error ? Reason(error, string.Empty) : null;
        }

        // Slack answers with a word such as "invalid_blocks".
        return body.Length is > 0 and < 100 && !body.Contains('<', StringComparison.Ordinal) ? body.Trim() : null;
    }
}
