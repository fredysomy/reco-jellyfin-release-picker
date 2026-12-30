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

    internal static string RawStr(JsonElement e, string name, int max)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var x = (v.GetString() ?? string.Empty).Trim();
        return x.Length <= max ? x : x[..max];
    }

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

    internal static bool? NBool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : null;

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
        var guid = ArrJson.RawStr(r, "guid", 8192);
        var indexerId = ArrJson.Int(r, "indexerId");
        if (guid.Length == 0 || indexerId <= 0)
        {
            return null;
        }

        var quality = Quality(r);
        var q = ArrJson.Obj(r, "quality");
        var revision = MappingRevision(ArrJson.Obj(q, "revision"));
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
            QualityRevision = revision,
            Languages = Names(r, "languages"),
            AgeDays = ArrJson.NDbl(r, "age"),
            PublishDate = Optional(r, "publishDate"),
            ReleaseGroup = Optional(r, "releaseGroup"),
            Protocol = ArrJson.Str(r, "protocol") is { Length: > 0 } p ? p : null,
            CustomFormats = Names(r, "customFormats"),
            CustomFormatScore = ArrJson.NInt(r, "customFormatScore"),
            Rejections = Strings(r, "rejections"),
            Rejected = ArrJson.Bool(r, "rejected"),
            Approved = ArrJson.NBool(r, "approved"),
            TemporarilyRejected = ArrJson.Bool(r, "temporarilyRejected"),
            IndexerFlags = Names(r, "indexerFlags"),
            InfoUrl = Optional(r, "infoUrl"),
            CommentUrl = Optional(r, "commentUrl"),
            DownloadAllowed = ArrJson.NBool(r, "downloadAllowed"),
            SeriesTitle = Optional(r, "seriesTitle"),
            TvdbId = ArrJson.NInt(r, "tvdbId"),
            SeasonNumber = ArrJson.NInt(r, "seasonNumber"),
            EpisodeNumbers = Ints(r, "episodeNumbers"),
            FullSeason = ArrJson.NBool(r, "fullSeason"),
            MappedSeasonNumber = ArrJson.NInt(r, "mappedSeasonNumber"),
            MappedEpisodeNumbers = Ints(r, "mappedEpisodeNumbers"),
            MappedEpisodeInfo = MappedEpisodes(r),
            SceneMapping = SceneMapping(r),
            AbsoluteEpisodeNumbers = Ints(r, "absoluteEpisodeNumbers"),
            IsAbsoluteNumbering = ArrJson.Bool(r, "isAbsoluteNumbering"),
            EpisodeRequested = ArrJson.NBool(r, "episodeRequested"),
            TmdbId = ArrJson.NInt(r, "tmdbId"),
            ImdbId = Optional(r, "imdbId"),
            DownloadUrl = RawUrl(r, "downloadUrl"),
            MagnetUrl = RawUrl(r, "magnetUrl"),
            InfoHash = RawUrl(r, "infoHash"),
        };
    }

    private static QualityRevisionEntry? MappingRevision(JsonElement revision)
    {
        if (revision.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var version = ArrJson.Str(revision, "version");
        if (version.Length == 0 && revision.TryGetProperty("version", out var raw) && raw.ValueKind == JsonValueKind.Number)
        {
            version = ArrJson.Clip(raw.GetRawText());
        }

        return new QualityRevisionEntry
        {
            Version = version.Length > 0 ? version : null,
            IsRepack = ArrJson.Bool(revision, "isRepack"),
            Real = ArrJson.Bool(revision, "real"),
        };
    }

    private static string? Optional(JsonElement e, string name)
        => ArrJson.Str(e, name) is { Length: > 0 } s ? s : null;

    private static string? RawUrl(JsonElement e, string name)
        => ArrJson.RawStr(e, name, 8192) is { Length: > 0 } s ? s : null;

    private static List<string> Names(JsonElement e, string name)
        => ArrJson.Arr(e, name)
            .Select(x => x.ValueKind == JsonValueKind.String ? ArrJson.Clip(x.GetString()) : x.ValueKind == JsonValueKind.Object ? ArrJson.Str(x, "name") : string.Empty)
            .Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Take(100).ToList();

    private static List<string> Strings(JsonElement e, string name)
        => ArrJson.Arr(e, name).Select(x => x.ValueKind == JsonValueKind.String ? ArrJson.Clip(x.GetString()) : string.Empty).Where(x => x.Length > 0).Take(100).ToList();

    private static List<int> Ints(JsonElement e, string name)
        => ArrJson.Arr(e, name).Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)).Select(x => x.GetInt32()).Take(500).ToList();

    private static List<MappedEpisodeEntry> MappedEpisodes(JsonElement e)
        => ArrJson.Arr(e, "mappedEpisodeInfo").Where(x => x.ValueKind == JsonValueKind.Object).Take(500).Select(x => new MappedEpisodeEntry
        {
            SeasonNumber = ArrJson.NInt(x, "seasonNumber"),
            EpisodeNumber = ArrJson.NInt(x, "episodeNumber"),
            Title = Optional(x, "title"),
        }).ToList();

    private static JsonElement? SceneMapping(JsonElement e)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("sceneMapping", out var v) && v.ValueKind is JsonValueKind.Object or JsonValueKind.Array
            ? v.Clone()
            : null;

    private static string Quality(JsonElement r)
    {
        var q = ArrJson.Obj(r, "quality");
        var qq = ArrJson.Obj(q, "quality");
        return qq.ValueKind == JsonValueKind.Object ? ArrJson.Str(qq, "name") : ArrJson.Str(q, "name");
    }

    private static IEnumerable<JsonElement> Enumerable(JsonElement root)
        => root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : System.Array.Empty<JsonElement>();
}
