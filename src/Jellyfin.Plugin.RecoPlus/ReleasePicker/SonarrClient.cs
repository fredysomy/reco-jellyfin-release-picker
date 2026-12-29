using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Sonarr API v3 client for the release picker.</summary>
public sealed class SonarrClient : ArrClient
{
    private readonly ReleaseSourceCache? _sources;

    public SonarrClient(HttpClient http, string baseUrl, string apiKey, ReleaseSourceCache? sources = null)
        : base(http, baseUrl, apiKey, "Sonarr")
    {
        _sources = sources;
    }

    /// <summary>Every series known to Sonarr, without files first then newest added first.</summary>
    public async Task<List<SeriesEntry>> SeriesAsync(CancellationToken ct)
        => ReleaseMapper.SeriesList(await GetJsonAsync("api/v3/series", ct).ConfigureAwait(false));

    /// <summary>Episodes of one season (for the optional episode selector).</summary>
    public async Task<List<EpisodeEntry>> EpisodesAsync(int seriesId, int seasonNumber, CancellationToken ct)
    {
        if (seriesId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seriesId));
        }

        if (seasonNumber < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seasonNumber));
        }

        var path = string.Create(CultureInfo.InvariantCulture, $"api/v3/episode?seriesId={seriesId}&seasonNumber={seasonNumber}");
        return ReleaseMapper.Episodes(await GetJsonAsync(path, ct).ConfigureAwait(false));
    }

    /// <summary>Interactive search for a series season, optionally narrowed to one episode.</summary>
    public async Task<List<ReleaseEntry>> ReleasesAsync(int seriesId, int seasonNumber, int? episodeNumber, CancellationToken ct)
    {
        if (seriesId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seriesId));
        }

        if (seasonNumber < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seasonNumber));
        }

        if (episodeNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(episodeNumber));
        }

        var path = string.Create(CultureInfo.InvariantCulture, $"api/v3/release?seriesId={seriesId}&seasonNumber={seasonNumber}")
            + (episodeNumber is int ep ? string.Create(CultureInfo.InvariantCulture, $"&episodeNumber={ep}") : string.Empty);
        var releases = ReleaseMapper.Releases(await GetJsonAsync(path, ct).ConfigureAwait(false));
        foreach (var release in releases)
        {
            if (release.Seasons.Count == 0)
            {
                release.Seasons.Add(seasonNumber);
            }
        }

        _sources?.Remember(releases);
        return releases;
    }

    /// <summary>Grabs a release from the search cache by its guid and indexer identifier.</summary>
    public Task GrabAsync(string guid, int indexerId, CancellationToken ct)
        => PostJsonAsync("api/v3/release", new { guid, indexerId }, ct);

    /// <summary>Disables automatic monitoring for a series while retaining it in Sonarr.</summary>
    public Task SetMonitoredAsync(int seriesId, bool monitored, CancellationToken ct)
        => PutJsonAsync("api/v3/series/editor", new { seriesIds = new[] { seriesId }, monitored }, ct);
}
