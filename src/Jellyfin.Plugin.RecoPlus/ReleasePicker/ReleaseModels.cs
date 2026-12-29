using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>A movie known to Radarr, as shown in the release picker.</summary>
public sealed class MovieEntry
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("tmdbId")]
    public int TmdbId { get; set; }

    [JsonPropertyName("hasFile")]
    public bool HasFile { get; set; }

    [JsonPropertyName("file")]
    public string? File { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("added")]
    public string? Added { get; set; }
}

/// <summary>A season of a series known to Sonarr.</summary>
public sealed class SeasonEntry
{
    [JsonPropertyName("seasonNumber")]
    public int SeasonNumber { get; set; }

    [JsonPropertyName("monitored")]
    public bool Monitored { get; set; }

    [JsonPropertyName("episodeCount")]
    public int EpisodeCount { get; set; }

    [JsonPropertyName("episodeFileCount")]
    public int EpisodeFileCount { get; set; }
}

/// <summary>A series known to Sonarr, with its seasons, as shown in the release picker.</summary>
public sealed class SeriesEntry
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("tmdbId")]
    public int TmdbId { get; set; }

    [JsonPropertyName("hasFile")]
    public bool HasFile { get; set; }

    [JsonPropertyName("episodeCount")]
    public int EpisodeCount { get; set; }

    [JsonPropertyName("episodeFileCount")]
    public int EpisodeFileCount { get; set; }

    [JsonPropertyName("added")]
    public string? Added { get; set; }

    [JsonPropertyName("seasons")]
    public List<SeasonEntry> Seasons { get; set; } = new();
}

/// <summary>An episode of a series known to Sonarr.</summary>
public sealed class EpisodeEntry
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("seasonNumber")]
    public int SeasonNumber { get; set; }

    [JsonPropertyName("episodeNumber")]
    public int EpisodeNumber { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("airDateUtc")]
    public string? AirDateUtc { get; set; }

    [JsonPropertyName("hasFile")]
    public bool HasFile { get; set; }

    [JsonPropertyName("monitored")]
    public bool Monitored { get; set; }
}

/// <summary>Revision of a release quality (Radarr and Sonarr release JSON).</summary>
public sealed class QualityRevisionEntry
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("isRepack")]
    public bool IsRepack { get; set; }

    [JsonPropertyName("real")]
    public bool Real { get; set; }
}

/// <summary>An episode matched by a scene mapping.</summary>
public sealed class MappedEpisodeEntry
{
    [JsonPropertyName("seasonNumber")]
    public int? SeasonNumber { get; set; }

    [JsonPropertyName("episodeNumber")]
    public int? EpisodeNumber { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }
}

/// <summary>An indexed release returned by Radarr's or Sonarr's interactive search.</summary>
public sealed class ReleaseEntry
{
    [JsonPropertyName("guid")]
    public string Guid { get; set; } = string.Empty;

    [JsonPropertyName("indexerId")]
    public int IndexerId { get; set; }

    [JsonPropertyName("indexer")]
    public string Indexer { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("seeders")]
    public int? Seeders { get; set; }

    [JsonPropertyName("leechers")]
    public int? Leechers { get; set; }

    [JsonPropertyName("quality")]
    public string? Quality { get; set; }

    [JsonPropertyName("qualityRevision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QualityRevisionEntry? QualityRevision { get; set; }

    [JsonPropertyName("languages")]
    public List<string> Languages { get; set; } = new();

    [JsonPropertyName("ageDays")]
    public double? AgeDays { get; set; }

    [JsonPropertyName("publishDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PublishDate { get; set; }

    [JsonPropertyName("releaseGroup")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReleaseGroup { get; set; }

    [JsonPropertyName("protocol")]
    public string? Protocol { get; set; }

    [JsonPropertyName("customFormats")]
    public List<string> CustomFormats { get; set; } = new();

    [JsonPropertyName("customFormatScore")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CustomFormatScore { get; set; }

    [JsonPropertyName("rejections")]
    public List<string> Rejections { get; set; } = new();

    [JsonPropertyName("rejected")]
    public bool Rejected { get; set; }

    [JsonPropertyName("approved")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Approved { get; set; }

    [JsonPropertyName("temporarilyRejected")]
    public bool TemporarilyRejected { get; set; }

    [JsonPropertyName("indexerFlags")]
    public List<string> IndexerFlags { get; set; } = new();

    [JsonPropertyName("infoUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InfoUrl { get; set; }

    [JsonPropertyName("commentUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommentUrl { get; set; }

    [JsonPropertyName("downloadAllowed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DownloadAllowed { get; set; }

    [JsonPropertyName("seriesTitle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SeriesTitle { get; set; }

    [JsonPropertyName("tvdbId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TvdbId { get; set; }

    [JsonPropertyName("seasonNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SeasonNumber { get; set; }

    [JsonPropertyName("episodeNumbers")]
    public List<int> EpisodeNumbers { get; set; } = new();

    [JsonPropertyName("fullSeason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FullSeason { get; set; }

    [JsonPropertyName("mappedSeasonNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MappedSeasonNumber { get; set; }

    [JsonPropertyName("mappedEpisodeNumbers")]
    public List<int> MappedEpisodeNumbers { get; set; } = new();

    [JsonPropertyName("mappedEpisodeInfo")]
    public List<MappedEpisodeEntry> MappedEpisodeInfo { get; set; } = new();

    [JsonPropertyName("sceneMapping")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? SceneMapping { get; set; }

    [JsonPropertyName("absoluteEpisodeNumbers")]
    public List<int> AbsoluteEpisodeNumbers { get; set; } = new();

    [JsonPropertyName("isAbsoluteNumbering")]
    public bool IsAbsoluteNumbering { get; set; }

    [JsonPropertyName("episodeRequested")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EpisodeRequested { get; set; }

    [JsonPropertyName("seasons")]
    public List<int> Seasons { get; set; } = new();

    [JsonPropertyName("tmdbId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TmdbId { get; set; }

    [JsonPropertyName("imdbId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImdbId { get; set; }

    /// <summary>Indexer download URL, kept server-side for the torrent file listing only.</summary>
    [JsonIgnore]
    public string? DownloadUrl { get; set; }

    /// <summary>Magnet link from the indexer, kept server-side for the torrent file listing only.</summary>
    [JsonIgnore]
    public string? MagnetUrl { get; set; }

    /// <summary>BitTorrent info hash from the indexer, kept server-side for the torrent file listing only.</summary>
    [JsonIgnore]
    public string? InfoHash { get; set; }
}
