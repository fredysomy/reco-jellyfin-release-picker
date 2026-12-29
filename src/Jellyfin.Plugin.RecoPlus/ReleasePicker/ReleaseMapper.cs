using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Reads the bounded fields the release picker needs out of Radarr and Sonarr JSON answers.</summary>
internal static class ArrJson
{
    internal static string Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? Clip(v.GetString())
            : string.Empty;

    internal static int Int(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    internal static int? NInt(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    internal static long Long(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : 0;

    internal static double? NDbl(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    internal static bool Bool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    internal static IEnumerable<JsonElement> Arr(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    internal static JsonElement Obj(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    internal static string Clip(string? s)
    {
        var x = (s ?? string.Empty).Trim();
        return x.Length <= ArrClient.MaxText ? x : x[..ArrClient.MaxText];
    }
}

/// <summary>Maps Radarr and Sonarr JSON objects to the picker's models.</summary>
internal static class ReleaseMapper
{
    private const int MaxItems = 10_000;

    internal static MovieEntry Movie(JsonElement m)
    {
        var file = ArrJson.Obj(m, "movieFile");
        var added = ArrJson.Str(m, "added");
        return new MovieEntry
        {
            Id = ArrJson.Int(m, "id"),
            Title = ArrJson.Str(m, "title"),
            Year = ArrJson.NInt(m, "year"),
            TmdbId = ArrJson.Int(m, "tmdbId"),
            HasFile = ArrJson.Bool(m, "hasFile"),
            File = file.ValueKind == JsonValueKind.Object ? ArrJson.Str(file, "relativePath") is { Length: > 0 } f ? f : null : null,
            Size = file.ValueKind == JsonValueKind.Object ? ArrJson.Long(file, "size") : 0,
            Added = added.Length > 0 ? added : null,
        };
    }

    internal static SeriesEntry Series(JsonElement s)
    {
        var stats = ArrJson.Obj(s, "statistics");
        var added = ArrJson.Str(s, "added");
        return new SeriesEntry
        {
            Id = ArrJson.Int(s, "id"),
            Title = ArrJson.Str(s, "title"),
            Year = ArrJson.NInt(s, "year"),
            TmdbId = ArrJson.Int(s, "tmdbId"),
            EpisodeCount = stats.ValueKind == JsonValueKind.Object ? ArrJson.Int(stats, "episodeCount") : 0,
            EpisodeFileCount = stats.ValueKind == JsonValueKind.Object ? ArrJson.Int(stats, "episodeFileCount") : 0,
            HasFile = stats.ValueKind == JsonValueKind.Object && ArrJson.Int(stats, "episodeFileCount") > 0,
            Added = added.Length > 0 ? added : null,
            Seasons = ArrJson.Arr(s, "seasons").Select(Season).Where(x => x is not null).Select(x => x!).OrderBy(x => x.SeasonNumber).Take(200).ToList(),
        };
    }

    private static SeasonEntry? Season(JsonElement s)
    {
        if (s.ValueKind != JsonValueKind.Object || s.TryGetProperty("seasonNumber", out var n) is false || n.ValueKind != JsonValueKind.Number || !n.TryGetInt32(out var number))
        {
            return null;
        }

        var stats = ArrJson.Obj(s, "statistics");
        return new SeasonEntry
        {
            SeasonNumber = number,
            Monitored = ArrJson.Bool(s, "monitored"),
            EpisodeCount = stats.ValueKind == JsonValueKind.Object ? ArrJson.Int(stats, "episodeCount") : 0,
            EpisodeFileCount = stats.ValueKind == JsonValueKind.Object ? ArrJson.Int(stats, "episodeFileCount") : 0,
        };
    }

    internal static EpisodeEntry Episode(JsonElement e) => new()
    {
        Id = ArrJson.Int(e, "id"),
        SeasonNumber = ArrJson.Int(e, "seasonNumber"),
        EpisodeNumber = ArrJson.Int(e, "episodeNumber"),
        Title = ArrJson.Str(e, "title"),
        AirDateUtc = ArrJson.Str(e, "airDateUtc") is { Length: > 0 } d ? d : null,
        HasFile = ArrJson.Bool(e, "hasFile"),
        Monitored = ArrJson.Bool(e, "monitored"),
    };

    internal static List<MovieEntry> Movies(JsonElement root)
        => Enumerable(root).Select(Movie).Where(m => m.Id > 0).OrderBy(m => m.HasFile).ThenByDescending(m => m.Added ?? string.Empty, StringComparer.Ordinal).Take(MaxItems).ToList();

    internal static List<SeriesEntry> SeriesList(JsonElement root)
        => Enumerable(root).Select(Series).Where(s => s.Id > 0).OrderBy(s => s.HasFile).ThenByDescending(s => s.Added ?? string.Empty, StringComparer.Ordinal).Take(MaxItems).ToList();

    internal static List<EpisodeEntry> Episodes(JsonElement root)
        => Enumerable(root).Select(Episode).Where(e => e.Id > 0).OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).Take(MaxItems).ToList();

    internal static List<ReleaseEntry> Releases(JsonElement root)
        => Enumerable(root).Select(Release).Where(r => r is not null).Select(r => r!).Take(MaxItems).ToList();

    private static ReleaseEntry? Release(JsonElement r)
    {
        var guid = ArrJson.Str(r, "guid");
        var indexerId = ArrJson.Int(r, "indexerId");
        if (guid.Length == 0 || indexerId <= 0)
        {
            return null;
        }

        var quality = Quality(r);
        return new ReleaseEntry
        {
            Guid = guid,
            IndexerId = indexerId,
            Indexer = ArrJson.Str(r, "indexer"),
            Title = ArrJson.Str(r, "title"),
            Size = ArrJson.Long(r, "size"),
            Seeders = ArrJson.NInt(r, "seeders"),
            Leechers = ArrJson.NInt(r, "leechers"),
            Quality = quality.Length > 0 ? quality : null,
            Languages = ArrJson.Arr(r, "languages").Select(l => ArrJson.Str(l, "name")).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Take(100).ToList(),
            AgeDays = ArrJson.NDbl(r, "age"),
            Protocol = ArrJson.Str(r, "protocol") is { Length: > 0 } p ? p : null,
            Rejections = ArrJson.Arr(r, "rejections").Select(x => x.ValueKind == JsonValueKind.String ? ArrJson.Clip(x.GetString()) : string.Empty).Where(x => x.Length > 0).Take(100).ToList(),
            SeasonNumber = ArrJson.NInt(r, "seasonNumber"),
            MappedSeasonNumber = ArrJson.NInt(r, "mappedSeasonNumber"),
        };
    }

    private static string Quality(JsonElement r)
    {
        var q = ArrJson.Obj(r, "quality");
        var qq = ArrJson.Obj(q, "quality");
        return qq.ValueKind == JsonValueKind.Object ? ArrJson.Str(qq, "name") : ArrJson.Str(q, "name");
    }

    private static IEnumerable<JsonElement> Enumerable(JsonElement root)
        => root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : System.Array.Empty<JsonElement>();
}
