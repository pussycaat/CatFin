using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Messengers;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CatFin;

public sealed record SampleResult(bool Ok, string? Error);

[ApiController]
[Route("CatFin")]
public class CatFinController(Announcer announcer) : ControllerBase
{
    /// <summary>Sends the latest film or episode to one destination of the saved settings.</summary>
    [HttpPost("Sample")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SampleResult>> Sample([FromQuery] string destination, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        if (config.Destinations.FirstOrDefault(candidate => candidate.Id == destination) is not { } found)
        {
            return new SampleResult(false, "There is no such destination");
        }

        if (announcer.Problem(found) is { } problem)
        {
            return new SampleResult(false, problem);
        }

        if (announcer.Latest(config) is not { } group)
        {
            return new SampleResult(false, "The selected libraries have no films or episodes yet");
        }

        try
        {
            var news = await announcer.BuildAsync(config, group, cancellationToken).ConfigureAwait(false);
            await announcer.SendAsync(found, news, cancellationToken).ConfigureAwait(false);
            return new SampleResult(true, null);
        }
        catch (Exception exception) when (exception is MessengerException or HttpRequestException)
        {
            return new SampleResult(false, exception.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SampleResult(false, "No answer within a minute");
        }
    }

    /// <summary>
    /// A poster for the messengers that fetch it themselves. Open to everybody, as the
    /// images of Jellyfin itself are.
    /// </summary>
    [HttpGet("Poster/{id:guid}.jpeg")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Poster(Guid id, CancellationToken cancellationToken)
        => await announcer.PosterAsync(id, cancellationToken).ConfigureAwait(false) is { } image
            ? File(image, "image/jpeg")
            : NotFound();
}
