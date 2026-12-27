using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CatFin;

public sealed record SampleResult(bool Ok, string? Error);

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("CatFin")]
public class CatFinController(Announcer announcer) : ControllerBase
{
    /// <summary>Posts the latest film or episode with the saved settings.</summary>
    [HttpPost("Sample")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SampleResult>> Sample(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        if (string.IsNullOrWhiteSpace(config.BotToken) || string.IsNullOrWhiteSpace(config.ChatId))
        {
            return new SampleResult(false, "Bot token or chat ID is empty");
        }

        if (announcer.Latest() is not { } group)
        {
            return new SampleResult(false, "The library has no films or episodes yet");
        }

        try
        {
            await announcer.AnnounceAsync(config, group, cancellationToken).ConfigureAwait(false);
            return new SampleResult(true, null);
        }
        catch (TelegramException exception)
        {
            return new SampleResult(false, exception.Message);
        }
        catch (HttpRequestException exception)
        {
            return new SampleResult(false, exception.Message);
        }
    }
}
