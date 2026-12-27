using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.CatFin;

/// <summary>What the plugin needs to know about a film or an episode.</summary>
public sealed record MediaEntry
{
    public required Guid Id { get; init; }

    public required bool IsMovie { get; init; }

    public string Name { get; init; } = string.Empty;

    public int? Year { get; init; }

    public string SeriesName { get; init; } = string.Empty;

    public Guid SeriesId { get; init; }

    public Guid SeasonId { get; init; }

    public int? Season { get; init; }

    public int? Number { get; init; }

    public int? NumberEnd { get; init; }

    /// <summary>Whether Jellyfin has found the item in a metadata database.</summary>
    public bool Identified { get; init; }

    /// <summary>Whether the item is only in libraries that are switched off.</summary>
    [JsonIgnore]
    public bool Excluded { get; init; }

    /// <summary>
    /// Gets a key that survives a renamed folder or a replaced file, which give an item a new id.
    /// </summary>
    [JsonIgnore]
    public string Key => IsMovie
        ? string.Create(CultureInfo.InvariantCulture, $"movie|{Name}|{Year}")
        : SeriesPrefix + string.Create(CultureInfo.InvariantCulture, $"{Season}|{(Number is null ? Name : Number)}");

    [JsonIgnore]
    public string SeriesPrefix => $"episode|{SeriesName}|";

    /// <summary>Gets what is posted together: a film (all its versions) or a series.</summary>
    [JsonIgnore]
    public string Group => IsMovie ? Key : SeriesPrefix;
}
