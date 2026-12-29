using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Radarr API v3 client for the release picker.</summary>
public sealed class RadarrClient : ArrClient
{
    private readonly ReleaseSourceCache? _sources;

    public RadarrClient(HttpClient http, string baseUrl, string apiKey, ReleaseSourceCache? sources = null)
        : base(http, baseUrl, apiKey, "Radarr")
    {
        _sources = sources;
    }

    /// <summary>Every movie known to Radarr, missing files first then newest added first.</summary>
    public async Task<List<MovieEntry>> MoviesAsync(CancellationToken ct)
        => ReleaseMapper.Movies(await GetJsonAsync("api/v3/movie", ct).ConfigureAwait(false));

    /// <summary>Interactive search for a movie (queries every indexer).</summary>
    public async Task<List<ReleaseEntry>> ReleasesAsync(int movieId, CancellationToken ct)
    {
        if (movieId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(movieId));
        }

        var path = string.Create(CultureInfo.InvariantCulture, $"api/v3/release?movieId={movieId}");
        var releases = ReleaseMapper.Releases(await GetJsonAsync(path, ct).ConfigureAwait(false));
        _sources?.Remember(releases);
        return releases;
    }

    /// <summary>Grabs a release from the search cache by its guid and indexer identifier.</summary>
    public Task GrabAsync(string guid, int indexerId, CancellationToken ct)
        => PostJsonAsync("api/v3/release", new { guid, indexerId }, ct);

    /// <summary>Disables automatic monitoring for a movie while retaining it in Radarr.</summary>
    public Task SetMonitoredAsync(int movieId, bool monitored, CancellationToken ct)
        => PutJsonAsync("api/v3/movie/editor", new { movieIds = new[] { movieId }, monitored }, ct);
}
