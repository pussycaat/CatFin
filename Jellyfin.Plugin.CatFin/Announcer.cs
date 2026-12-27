using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CatFin.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Reads the library and turns a group of new items into a Telegram message.</summary>
public sealed class Announcer(
    ILibraryManager libraryManager, IImageProcessor imageProcessor, TelegramClient telegram, ILogger<Announcer> logger)
{
    public List<MediaEntry> ReadLibrary()
        => libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true
        }).Select(ToEntry).ToList();

    /// <summary>The most recently added film or episode, for a sample message.</summary>
    public NewsGroup? Latest()
    {
        var item = libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            OrderBy = [(ItemSortBy.DateCreated, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
            Limit = 1
        }).FirstOrDefault();
        return item is null ? null : new NewsGroup([ToEntry(item)], false);
    }

    public async Task AnnounceAsync(PluginConfiguration config, NewsGroup group, CancellationToken cancellationToken)
    {
        var builder = new MessageBuilder(config.Language);
        var first = group.Items[0];
        var item = Find(first.Id);
        string text;
        byte[]? photo;
        if (first.IsMovie)
        {
            text = builder.Movie(first, Overview(item), Link(first.Id));
            photo = await PosterAsync(item).ConfigureAwait(false);
        }
        else
        {
            var series = Find(first.SeriesId);
            var single = !group.IsNewSeries && group.Items.All(entry => entry.Key == first.Key);
            var season = !group.IsNewSeries && group.Items.All(entry => entry.SeasonId == first.SeasonId)
                ? Find(first.SeasonId)
                : null;
            text = single
                ? builder.Episode(first, Overview(item) ?? Overview(series), Link(first.Id))
                : builder.Series(group, series?.ProductionYear, Overview(series), Link(series?.Id ?? first.Id));
            photo = await PosterAsync(season, series).ConfigureAwait(false);
        }

        await telegram.SendAsync(config, text, photo, cancellationToken).ConfigureAwait(false);

        string? Overview(BaseItem? from)
            => config.SendOverview && !string.IsNullOrWhiteSpace(from?.Overview) ? from.Overview : null;

        string? Link(Guid id)
            => string.IsNullOrWhiteSpace(config.ServerUrl)
                ? null
                : builder.Link($"{config.ServerUrl.Trim().TrimEnd('/')}/web/#/details?id={id:N}");

        async Task<byte[]?> PosterAsync(params BaseItem?[] candidates)
            => config.SendPoster ? await ReadPosterAsync(candidates, cancellationToken).ConfigureAwait(false) : null;
    }

    // GetItemById throws on an empty id.
    private BaseItem? Find(Guid id) => id == Guid.Empty ? null : libraryManager.GetItemById(id);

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

    /// <summary>The first poster that exists, scaled down: Telegram takes 10 MB at most.</summary>
    private async Task<byte[]?> ReadPosterAsync(IEnumerable<BaseItem?> candidates, CancellationToken cancellationToken)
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
                return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not read the poster of {Name}", item.Name);
            }
        }

        return null;
    }
}
