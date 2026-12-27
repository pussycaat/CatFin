using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CatFin.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public string BotToken { get; set; } = string.Empty;

    public string ChatId { get; set; } = string.Empty;

    /// <summary>Topic of a group with topics, empty for none.</summary>
    public string ThreadId { get; set; } = string.Empty;

    /// <summary>Address for the link in the message. Empty leaves the link out.</summary>
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>"ru" or "en".</summary>
    public string Language { get; set; } = "ru";

    public bool EnableMovies { get; set; } = true;

    public bool EnableEpisodes { get; set; } = true;

    public bool SendPoster { get; set; } = true;

    public bool SendOverview { get; set; } = true;

    /// <summary>A series is posted once no new episodes of it have appeared for this long.</summary>
    public int QuietMinutes { get; set; } = 15;

    /// <summary>An item without metadata is posted as it is after this long.</summary>
    public int MetadataWaitMinutes { get; set; } = 60;
}
