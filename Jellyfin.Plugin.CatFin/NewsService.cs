using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CatFin.Configuration;
using Jellyfin.Plugin.CatFin.Messengers;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CatFin;

/// <summary>How a check started by hand has ended.</summary>
public enum RunStatus
{
    /// <summary>Done; what is in the queue is being sent.</summary>
    Checked,

    /// <summary>There is nothing to post: no such item, or it has no episodes.</summary>
    Empty,

    /// <summary>The first check: the library is remembered, nothing is posted.</summary>
    Remembered,

    /// <summary>The first check is not possible yet: the library is empty or being scanned.</summary>
    NotReady,

    /// <summary>There is nowhere to post to.</summary>
    NoDestination,

    /// <summary>Messages are being sent right now.</summary>
    Busy
}

/// <param name="Status">How the check has ended.</param>
/// <param name="Queued">Messages that are being sent.</param>
/// <param name="Waiting">Items that still wait for metadata.</param>
public sealed record RunResult(RunStatus Status, int Queued = 0, int Waiting = 0);

/// <summary>Looks for new items every minute, reading the library only when there may be some.</summary>
public sealed class NewsService(ILibraryManager libraryManager, Announcer announcer, ILogger<NewsService> logger)
    : BackgroundService
{
    private static readonly TimeSpan _tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _fullCheck = TimeSpan.FromHours(1);
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMinutes(5);

    // After this a message is no longer news.
    private static readonly TimeSpan _giveUp = TimeSpan.FromDays(3);

    // Telegram allows about 20 messages a minute per channel.
    private static readonly TimeSpan _pause = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan _busyWait = TimeSpan.FromSeconds(5);

    // One check at a time: both the timer and the button change the state.
    private readonly SemaphoreSlim _gate = new(1);
    private readonly SemaphoreSlim _wake = new(0);

    // When to try again: a destination that does not answer, or one message it has refused.
    private readonly Dictionary<string, DateTime> _paused = [];

    private volatile bool _changed = true;
    private DateTime _nextFullCheck;
    private DateTime _notBefore;
    private TrackerState? _state;

    /// <summary>
    /// Looks for new items at once, without waiting for more episodes. Sending is left to the
    /// background, as many messages take longer than a browser waits.
    /// </summary>
    public Task<RunResult> RunNowAsync(CancellationToken cancellationToken) => WithStateAsync(
        (config, state, stateFile) => LookForNews(config, stateFile, DateTime.UtcNow, TimeSpan.Zero),
        RunStatus.Remembered,
        cancellationToken);

    /// <summary>Posts a film, a series or a season, whether it is new or not.</summary>
    public Task<RunResult> AnnounceAsync(Guid id, CancellationToken cancellationToken)
    {
        if (announcer.Group(id) is not { } group)
        {
            return Task.FromResult(new RunResult(RunStatus.Empty));
        }

        return WithStateAsync(
            (config, state, stateFile) =>
            {
                state.Queue.Add(new QueuedNews
                {
                    Group = group,
                    Since = DateTime.UtcNow,
                    Remaining = Usable(config).Select(destination => destination.Id).ToList()
                });

                // Or what is new among them would be posted a second time.
                foreach (var entry in group.Items)
                {
                    Tracker.MarkKnown(state, entry);
                }

                Save(stateFile, state);
            },
            null,
            cancellationToken);
    }

    /// <summary>Does something by hand and has the queue sent at once.</summary>
    /// <param name="action">What to do with the state.</param>
    /// <param name="afterFirstRun">The answer when the library has only now been remembered, or null to go on.</param>
    /// <param name="cancellationToken">Cancels the waiting for the timer.</param>
    private async Task<RunResult> WithStateAsync(
        Action<PluginConfiguration, TrackerState, string> action, RunStatus? afterFirstRun, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance!;
        if (!await _gate.WaitAsync(_busyWait, cancellationToken).ConfigureAwait(false))
        {
            return new RunResult(RunStatus.Busy);
        }

        try
        {
            var stateFile = Prepare(plugin);

            // Without a destination the new items would be remembered and never posted.
            if (!Usable(plugin.Configuration).Any())
            {
                return new RunResult(RunStatus.NoDestination);
            }

            if (_state is null)
            {
                LookForNews(plugin.Configuration, stateFile, DateTime.UtcNow, TimeSpan.Zero);
                if (_state is null)
                {
                    return new RunResult(RunStatus.NotReady);
                }

                if (afterFirstRun is { } status)
                {
                    return new RunResult(status);
                }
            }

            action(plugin.Configuration, _state, stateFile);

            // What has failed before is tried again at once too.
            _paused.Clear();
            _notBefore = default;
            _wake.Release();
            return new RunResult(RunStatus.Checked, _state.Queue.Count, _state.Pending.Count);
        }
        catch
        {
            _changed = true;
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public override void Dispose()
    {
        _gate.Dispose();
        _wake.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        libraryManager.ItemAdded += OnItemAdded;
        try
        {
            while (true)
            {
                await _wake.WaitAsync(_tick, stoppingToken).ConfigureAwait(false);
                await _gate.WaitAsync(stoppingToken).ConfigureAwait(false);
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
                finally
                {
                    _gate.Release();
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

        var stateFile = Prepare(plugin);
        if (_changed || now >= _nextFullCheck || _state is null or { Pending.Count: > 0 })
        {
            LookForNews(
                plugin.Configuration, stateFile, now, TimeSpan.FromMinutes(Math.Max(0, plugin.Configuration.QuietMinutes)));
        }

        if (_state is { Queue.Count: > 0 })
        {
            await DeliverAsync(plugin.Configuration, _state, stateFile, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Brings the settings up to date, reads the state and returns the path of its file.</summary>
    private string Prepare(Plugin plugin)
    {
        if (plugin.Configuration.MoveOldSettings())
        {
            plugin.SaveConfiguration();
        }

        var stateFile = Path.Combine(plugin.DataFolderPath, "state.json");
        _state ??= Load(stateFile);
        return stateFile;
    }

    private void LookForNews(PluginConfiguration config, string stateFile, DateTime now, TimeSpan quiet)
    {
        _changed = false;
        _nextFullCheck = now + _fullCheck;
        var library = announcer.ReadLibrary(config);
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

        var ready = Tracker.Update(
            _state,
            library,
            now,
            quiet,
            TimeSpan.FromMinutes(Math.Max(0, config.MetadataWaitMinutes)));
        foreach (var group in ready)
        {
            // What is switched off is remembered too, or it would all be posted once switched on.
            var destinations = (group.Items[0].IsMovie ? config.EnableMovies : config.EnableEpisodes)
                ? Usable(config).Select(destination => destination.Id).ToList()
                : [];
            if (destinations.Count > 0)
            {
                _state.Queue.Add(new QueuedNews { Group = group, Since = now, Remaining = destinations });
            }

            foreach (var entry in group.Items)
            {
                Tracker.MarkKnown(_state, entry);
            }
        }

        Save(stateFile, _state);
    }

    private async Task DeliverAsync(
        PluginConfiguration config, TrackerState state, string stateFile, CancellationToken cancellationToken)
    {
        foreach (var queued in state.Queue.ToList())
        {
            var now = DateTime.UtcNow;
            var name = queued.Group.Items[0] is { IsMovie: true } movie ? movie.Name : queued.Group.Items[0].SeriesName;

            // A destination that has been deleted or switched off meanwhile no longer waits.
            var usable = Usable(config).Where(destination => queued.Remaining.Contains(destination.Id)).ToList();
            queued.Remaining = usable.Select(destination => destination.Id).ToList();
            if (now - queued.Since > _giveUp && usable.Count > 0)
            {
                logger.LogWarning("{Name}: given up after three days", name);
                queued.Remaining = [];
            }

            var due = usable.Where(destination => queued.Remaining.Contains(destination.Id)
                && !IsPaused(destination.Id, now) && !IsPaused(Refused(destination, queued), now)).ToList();
            if (due.Count > 0)
            {
                var news = await announcer.BuildAsync(config, queued.Group, cancellationToken).ConfigureAwait(false);
                var sent = await Task.WhenAll(due.Select(destination => TrySendAsync(destination, queued, news, name, cancellationToken)))
                    .ConfigureAwait(false);
                queued.Remaining.RemoveAll(id => sent.Contains(id));
            }

            if (queued.Remaining.Count == 0)
            {
                state.Queue.Remove(queued);
            }

            Save(stateFile, state);
            if (due.Count > 0)
            {
                await Task.Delay(_pause, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Returns the id of the destination when it has got the message.</summary>
    private async Task<string?> TrySendAsync(
        Destination destination, QueuedNews queued, News news, string name, CancellationToken cancellationToken)
    {
        try
        {
            await announcer.SendAsync(destination, news, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("{Name}: posted to {Messenger}", name, destination.Type);
            return destination.Id;
        }
        catch (Exception exception)
        {
            // When the server is stopping, what the others have got must still be saved.
            if (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("{Name}: not posted to {Messenger}, {Reason}", name, destination.Type, exception.Message);

                // A refused message must not hold up the ones after it.
                var key = exception is MessengerException { IsAboutMessage: true } ? Refused(destination, queued) : destination.Id;
                lock (_paused)
                {
                    _paused[key] = DateTime.UtcNow + _retryDelay;
                }
            }

            return null;
        }
    }

    private static string Refused(Destination destination, QueuedNews queued) => $"{destination.Id}|{queued.Group.Items[0].Id}";

    private bool IsPaused(string key, DateTime now) => _paused.TryGetValue(key, out var until) && now < until;

    private IEnumerable<Destination> Usable(PluginConfiguration config)
        => config.Destinations.Where(destination => destination.Enabled && announcer.Problem(destination) is null);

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
