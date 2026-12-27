using System;
using System.Diagnostics.CodeAnalysis;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CatFin.Configuration;

/// <summary>One chat or channel to post to. Which fields matter depends on the messenger.</summary>
public class Destination
{
    /// <summary>Stays the same while the destination exists; the queue refers to it.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>"telegram", "discord" and so on, see <see cref="Messengers.IMessenger.Types"/>.</summary>
    public string Type { get; set; } = "telegram";

    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    /// <summary>Webhook address, or the address of a Matrix or Signal server.</summary>
    public string Url { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    /// <summary>Chat, channel, room or recipients.</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>Topic or thread, empty for none.</summary>
    public string ThreadId { get; set; } = string.Empty;

    /// <summary>The phone number Signal sends from.</summary>
    public string Sender { get; set; } = string.Empty;
}

public class PluginConfiguration : BasePluginConfiguration
{
    [SuppressMessage("Performance", "CA1819", Justification = "The settings are stored as XML")]
    public Destination[] Destinations { get; set; } = [];

    /// <summary>
    /// Address of this server as seen from the internet: for the link, and for the messengers
    /// that fetch the poster themselves. Empty leaves both out.
    /// </summary>
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>"ru" or "en".</summary>
    public string Language { get; set; } = "en";

    public bool EnableMovies { get; set; } = true;

    public bool EnableEpisodes { get; set; } = true;

    /// <summary>Libraries not to post from. A library created later is posted.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "The settings are stored as XML")]
    public Guid[] ExcludedLibraries { get; set; } = [];

    public bool SendPoster { get; set; } = true;

    public bool SendOverview { get; set; } = true;

    /// <summary>A series is posted once no new episodes of it have appeared for this long.</summary>
    public int QuietMinutes { get; set; } = 15;

    /// <summary>An item without metadata is posted as it is after this long.</summary>
    public int MetadataWaitMinutes { get; set; } = 60;

    // Settings of version 1.0, when there was only Telegram. MoveOldSettings empties them.
    public string BotToken { get; set; } = string.Empty;

    public string ChatId { get; set; } = string.Empty;

    public string ThreadId { get; set; } = string.Empty;

    /// <summary>Turns the settings of version 1.0 into a destination.</summary>
    /// <returns>Whether anything has changed.</returns>
    public bool MoveOldSettings()
    {
        if (BotToken.Length == 0 && ChatId.Length == 0 && ThreadId.Length == 0)
        {
            return false;
        }

        if (Destinations.Length == 0)
        {
            Destinations = [new Destination { Type = "telegram", Token = BotToken, Target = ChatId, ThreadId = ThreadId }];
        }

        BotToken = ChatId = ThreadId = string.Empty;
        return true;
    }
}
