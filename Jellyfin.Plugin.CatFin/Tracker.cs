using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.CatFin;

/// <summary>What has been posted and what is waiting; saved between restarts.</summary>
public sealed class TrackerState
{
    public HashSet<Guid> Ids { get; set; } = [];

    public HashSet<string> Keys { get; set; } = [];

    /// <summary>Gets or sets the waiting items with the time each was first seen.</summary>
    public Dictionary<Guid, DateTime> Pending { get; set; } = [];

    /// <summary>Gets or sets what is ready but has not reached every destination yet.</summary>
    public List<QueuedNews> Queue { get; set; } = [];
}

public sealed record NewsGroup(IReadOnlyList<MediaEntry> Items, bool IsNewSeries);

public sealed class QueuedNews
{
    public required NewsGroup Group { get; init; }

    public required DateTime Since { get; init; }

    /// <summary>Gets or sets the ids of the destinations still to be served.</summary>
    public required List<string> Remaining { get; set; }
}

/// <summary>Decides what is new and when it is time to post it.</summary>
public static class Tracker
{
    public static TrackerState Adopt(IEnumerable<MediaEntry> library)
    {
        var state = new TrackerState();
        foreach (var entry in library)
        {
            MarkKnown(state, entry);
        }

        return state;
    }

    /// <summary>Updates the waiting items and returns the groups that are ready to be posted.</summary>
    public static List<NewsGroup> Update(
        TrackerState state, IEnumerable<MediaEntry> library, DateTime now, TimeSpan quiet, TimeSpan metadataWait)
    {
        var waiting = new List<MediaEntry>();
        foreach (var entry in library)
        {
            if (entry.Excluded)
            {
                // Remembered, or it would all be posted once the library is switched on. But only
                // by id: the same film in a library that is switched on is still news.
                state.Ids.Add(entry.Id);
            }
            else if (state.Ids.Contains(entry.Id))
            {
                // Keeps up with items renamed by a metadata refresh.
                state.Keys.Add(entry.Key);
            }
            else if (state.Keys.Contains(entry.Key))
            {
                state.Ids.Add(entry.Id);
            }
            else
            {
                waiting.Add(entry);
            }
        }

        state.Pending = waiting.ToDictionary(
            entry => entry.Id,
            entry => state.Pending.TryGetValue(entry.Id, out var seen) ? seen : now);

        var ready = new List<NewsGroup>();
        foreach (var group in waiting.GroupBy(entry => entry.Group))
        {
            var idle = now - group.Max(entry => state.Pending[entry.Id]);
            if (idle < quiet || (idle < metadataWait && !group.All(entry => entry.Identified)))
            {
                continue;
            }

            var items = group.OrderBy(entry => entry.Season ?? 0).ThenBy(entry => entry.Number ?? 0).ToList();
            var isNewSeries = !items[0].IsMovie
                && !state.Keys.Any(key => key.StartsWith(items[0].SeriesPrefix, StringComparison.Ordinal));
            ready.Add(new NewsGroup(items, isNewSeries));
        }

        return ready;
    }

    public static void MarkKnown(TrackerState state, MediaEntry entry)
    {
        state.Ids.Add(entry.Id);
        state.Keys.Add(entry.Key);
        state.Pending.Remove(entry.Id);
    }
}
