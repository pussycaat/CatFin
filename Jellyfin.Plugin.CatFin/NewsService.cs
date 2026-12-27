using System;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CatFin;

/// <summary>Looks for new items every minute, reading the library only when there may be some.</summary>
public sealed class NewsService(ILibraryManager libraryManager, Announcer announcer, ILogger<NewsService> logger)
    : BackgroundService
{
    private static readonly TimeSpan _tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _fullCheck = TimeSpan.FromHours(1);
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMinutes(5);

    // Telegram allows about 20 messages a minute per channel.
    private static readonly TimeSpan _pause = TimeSpan.FromSeconds(3);

    private volatile bool _changed = true;
    private DateTime _nextFullCheck;
    private DateTime _notBefore;
    private TrackerState? _state;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        libraryManager.ItemAdded += OnItemAdded;
        try
        {
            using var timer = new PeriodicTimer(_tick);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await CheckAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Looking for new items failed");
                    _changed = true;
                    _notBefore = DateTime.UtcNow + _retryDelay;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server is stopping.
        }
        finally
        {
            libraryManager.ItemAdded -= OnItemAdded;
        }
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e) => _changed = true;

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var plugin = Plugin.Instance;
        if (plugin is null || now < _notBefore)
        {
            return;
        }

        var stateFile = Path.Combine(plugin.DataFolderPath, "state.json");
        _state ??= Load(stateFile);
        if (!_changed && now < _nextFullCheck && _state is { Pending.Count: 0 })
        {
            return;
        }

        _changed = false;
        _nextFullCheck = now + _fullCheck;
        var library = announcer.ReadLibrary();
        if (_state is null)
        {
            // Remembering a library that is empty or half read would post the rest of it later.
            if (library.Count == 0 || libraryManager.IsScanRunning)
            {
                _changed = true;
                return;
            }

            _state = Tracker.Adopt(library);
            Save(stateFile, _state);
            logger.LogInformation("First run: remembered {Count} items, nothing posted", library.Count);
            return;
        }

        var config = plugin.Configuration;
        var ready = Tracker.Update(
            _state,
            library,
            now,
            TimeSpan.FromMinutes(Math.Max(0, config.QuietMinutes)),
            TimeSpan.FromMinutes(Math.Max(0, config.MetadataWaitMinutes)));
        Save(stateFile, _state);

        var configured = !string.IsNullOrWhiteSpace(config.BotToken) && !string.IsNullOrWhiteSpace(config.ChatId);
        foreach (var group in ready)
        {
            var name = group.Items[0].IsMovie ? group.Items[0].Name : group.Items[0].SeriesName;

            // What is switched off is remembered too, or it would all be posted once switched on.
            var send = configured && (group.Items[0].IsMovie ? config.EnableMovies : config.EnableEpisodes);
            if (send)
            {
                try
                {
                    await announcer.AnnounceAsync(config, group, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // Stays pending and is tried again later.
                    logger.LogWarning("{Name}: not posted, {Reason}", name, exception.Message);
                    _notBefore = DateTime.UtcNow + _retryDelay;
                    if (exception is TelegramException { Code: HttpStatusCode.BadRequest })
                    {
                        // About this one message, the others may still go through.
                        continue;
                    }

                    return;
                }
            }

            foreach (var entry in group.Items)
            {
                Tracker.MarkKnown(_state, entry);
            }

            Save(stateFile, _state);
            if (send)
            {
                logger.LogInformation("{Name}: posted, items: {Count}", name, group.Items.Count);
                await Task.Delay(_pause, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static TrackerState? Load(string path)
        => File.Exists(path) ? JsonSerializer.Deserialize<TrackerState>(File.ReadAllText(path)) : null;

    private static void Save(string path, TrackerState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, path, true);
    }
}
