using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;

namespace Jellyfin.Plugin.CatFin.Messengers;

public interface IMessenger
{
    /// <summary>Gets the values of <see cref="Destination.Type"/> this class serves.</summary>
    IReadOnlyList<string> Types { get; }

    /// <summary>Names the settings that must not be empty.</summary>
    IReadOnlyList<string> Required { get; }

    Task SendAsync(Destination destination, News news, CancellationToken cancellationToken);
}

/// <summary>A messenger refused a message. The text is its own answer and holds no secrets.</summary>
public sealed class MessengerException(HttpStatusCode code, string message) : Exception(message)
{
    /// <summary>
    /// Gets a value indicating whether the message itself is the problem, so that another one,
    /// or the same without the poster, may go through.
    /// </summary>
    public bool IsAboutMessage => code is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge
        or HttpStatusCode.UnsupportedMediaType or HttpStatusCode.UnprocessableEntity;
}
