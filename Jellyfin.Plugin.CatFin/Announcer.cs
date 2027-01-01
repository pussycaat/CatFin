using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CatFin.Configuration;
using Jellyfin.Plugin.CatFin.Messengers;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Reads the library and sends a group of new items to a destination.</summary>
public sealed class Announcer(
    ILibraryManager libraryManager, IImageProcessor imageProcessor, IEnumerable<IMessenger> messengers, ILogger<Announcer> logger)
{
    public List<MediaEntry> ReadLibrary(PluginConfiguration config)
    {
        var isExcluded = Exclusion(config);
        return libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true
        }).Select(item => ToEntry(item) with { Excluded = isExcluded(item) }).ToList();
    }

    /// <summary>The most recently added film or episode, for a sample message.</summary>
    public NewsGroup? Latest(PluginConfiguration config)
    {
        var isExcluded = Exclusion(config);
        var item = libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            OrderBy = [(ItemSortBy.DateCreated, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
            Limit = config.ExcludedLibraries.Length == 0 ? 1 : null
        }).FirstOrDefault(item => !isExcluded(item));
        return item is null ? null : new NewsGroup([ToEntry(item)], false);
    }

    /// <summary>A film, or all episodes of a series or a season; null when there is nothing to post.</summary>
    public NewsGroup? Group(Guid id)
    {
        var item = Find(id);
        if (item is Movie)
        {
            return new NewsGroup([ToEntry(item)], false);
        }

        var series = item as Series ?? (item as Season)?.FindParent<Series>();
        if (series is null)
        {
            return null;
        }

        // A season without a folder of its own is not a parent of its episodes.
        var episodes = libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            AncestorIds = [series.Id],
            IsVirtualItem = false,
            Recursive = true
        }).Select(ToEntry).Where(entry => item is Series || entry.SeasonId == id)
            .OrderBy(entry => entry.Season ?? 0).ThenBy(entry => entry.Number ?? 0).ToList();
        return episodes.Count == 0 ? null : new NewsGroup(episodes, item is Series);
    }

    /// <summary>What is wrong with the settings of a destination, or null.</summary>
    public string? Problem(Destination destination)
    {
        if (Messenger(destination) is not { } messenger)
        {
            return "Unknown messenger: " + destination.Type;
        }

        var empty = messenger.Required.Where(name => string.IsNullOrWhiteSpace(name switch
        {
            nameof(Destination.Url) => destination.Url,
            nameof(Destination.Token) => destination.Token,
            nameof(Destination.Target) => destination.Target,
            nameof(Destination.Sender) => destination.Sender,
            _ => throw new InvalidOperationException(name)
        })).ToList();
        return empty.Count == 0 ? null : "Empty settings: " + string.Join(", ", empty);
    }

    /// <summary>Builds the message. The poster is read here, once for all destinations.</summary>
    public async Task<News> BuildAsync(PluginConfiguration config, NewsGroup group, CancellationToken cancellationToken)
    {
        var builder = new NewsBuilder(config.Language);
        var server = string.IsNullOrWhiteSpace(config.ServerUrl) ? null : config.ServerUrl.Trim().TrimEnd('/');
        var first = group.Items[0];
        var item = Find(first.Id);
        News news;
        string? overview;
        Guid linkTo;
        BaseItem?[] posters;
        if (first.IsMovie)
        {
            news = builder.Movie(first);
            overview = item?.Overview;
            linkTo = first.Id;
            posters = [item];
        }
        else
        {
            var series = Find(first.SeriesId);
            var season = !group.IsNewSeries && group.Items.All(entry => entry.SeasonId == first.SeasonId)
                ? Find(first.SeasonId)
                : null;
            var single = !group.IsNewSeries && group.Items.All(entry => entry.Key == first.Key);
            news = single ? builder.Episode(first) : builder.Series(group, series?.ProductionYear);
            overview = single && !string.IsNullOrWhiteSpace(item?.Overview) ? item.Overview : series?.Overview;
            linkTo = single ? first.Id : series?.Id ?? first.Id;
            posters = [season, series];
        }

        var (owner, poster) = config.SendPoster
            ? await ReadPosterAsync(posters, cancellationToken).ConfigureAwait(false)
            : (null, null);
        return news with
        {
            Overview = config.SendOverview ? overview : null,
            LinkUrl = server is null ? null : $"{server}/web/#/details?id={linkTo:N}",
            Poster = poster,
            PosterUrl = server is null || owner is null ? null : $"{server}/CatFin/Poster/{owner.Id:N}.jpeg"
        };
    }

    public async Task SendAsync(Destination destination, News news, CancellationToken cancellationToken)
    {
        var messenger = Messenger(destination) ?? throw new InvalidOperationException(Problem(destination));
        try
        {
            await messenger.SendAsync(destination, news, cancellationToken).ConfigureAwait(false);
        }
        catch (MessengerException exception) when (exception.IsAboutMessage && news.HasPoster)
        {
            // Often it is about the picture. If it is not, this fails too.
            logger.LogInformation("{Messenger} refused the message with the poster: {Reason}", destination.Type, exception.Message);
            await messenger.SendAsync(destination, news.WithoutPoster(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The poster of a film, a series or a season, or null.</summary>
    public async Task<byte[]?> PosterAsync(Guid id, CancellationToken cancellationToken)
        => Find(id) is { } item and (Movie or Series or Season)
            ? (await ReadPosterAsync([item], cancellationToken).ConfigureAwait(false)).Image
            : null;

    // GetItemById throws on an empty id.
    private BaseItem? Find(Guid id) => id == Guid.Empty ? null : libraryManager.GetItemById(id);

    /// <summary>Tells whether an item is only in libraries that are switched off.</summary>
    private Func<BaseItem, bool> Exclusion(PluginConfiguration config)
    {
        if (config.ExcludedLibraries.Length == 0)
        {
            return _ => false;
        }

        var all = libraryManager.GetUserRootFolder().Children.OfType<Folder>().ToList();
        return item =>
        {
            var libraries = libraryManager.GetCollectionFolders(item, all);
            return libraries.Count > 0 && libraries.All(library => config.ExcludedLibraries.Contains(library.Id));
        };
    }

    private IMessenger? Messenger(Destination destination)
        => messengers.FirstOrDefault(messenger => messenger.Types.Contains(destination.Type));

    private static MediaEntry ToEntry(BaseItem item)
    {
        // Jellyfin fills in the series and the season of an episode only when it reads the
        // metadata. Until then they are found through the parent folders.
        var episode = item as Episode;
        var series = episode is not null && (episode.SeriesId == Guid.Empty || string.IsNullOrEmpty(episode.SeriesName))
            ? episode.FindParent<Series>()
            : null;
        var season = episode is not null && (episode.SeasonId == Guid.Empty || episode.ParentIndexNumber is null)
            ? episode.FindParent<Season>()
            : null;
        return new MediaEntry
        {
            Id = item.Id,
            IsMovie = episode is null,
            Name = item.Name ?? string.Empty,
            Year = item.ProductionYear,
            SeriesName = series?.Name ?? episode?.SeriesName ?? string.Empty,
            SeriesId = series?.Id ?? episode?.SeriesId ?? Guid.Empty,
            SeasonId = season?.Id ?? episode?.SeasonId ?? Guid.Empty,
            Season = item.ParentIndexNumber ?? season?.IndexNumber,
            Number = item.IndexNumber,
            NumberEnd = episode?.IndexNumberEnd,
            Identified = item.ProviderIds.Count > 0
        };
    }

    /// <summary>The first poster that exists, scaled down: messengers limit the size.</summary>
    private async Task<(BaseItem? Owner, byte[]? Image)> ReadPosterAsync(
        IEnumerable<BaseItem?> candidates, CancellationToken cancellationToken)
    {
        foreach (var item in candidates)
        {
            var image = item?.GetImageInfo(ImageType.Primary, 0);
            if (item is null || image is null)
            {
                continue;
            }

            try
            {
                if (!image.IsLocalFile)
                {
                    image = await libraryManager.ConvertImageToLocal(item, image, 0).ConfigureAwait(false);
                }

                var (path, _, _) = await imageProcessor.ProcessImage(new ImageProcessingOptions
                {
                    Item = item,
                    ItemId = item.Id,
                    Image = image,
                    ImageIndex = 0,
                    MaxWidth = 1000,
                    Quality = 90,
                    SupportedOutputFormats = [ImageFormat.Jpg]
                }).ConfigureAwait(false);
                return (item, await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not read the poster of {Name}", item.Name);
            }
        }

        return (null, null);
    }
}
