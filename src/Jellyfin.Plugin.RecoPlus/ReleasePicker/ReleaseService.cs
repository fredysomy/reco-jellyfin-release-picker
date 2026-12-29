using System;
using System.Net.Http;
using Jellyfin.Plugin.RecoPlus.Data;
using Microsoft.Extensions.Logging;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Creates Radarr, Sonarr and torrent metadata clients from the configuration and bound secrets.</summary>
public sealed class ReleaseService
{
    /// <summary>Named HTTP client of Radarr (no redirect followed, no HTTP logging).</summary>
    public const string RadarrHttpName = "RecoPlusRadarr";

    /// <summary>Named HTTP client of Sonarr (no redirect followed, no HTTP logging).</summary>
    public const string SonarrHttpName = "RecoPlusSonarr";

    /// <summary>Named HTTP client used for .torrent downloads and the metadata helper (no redirect, no logging).</summary>
    public const string TorrentHttpName = "RecoPlusTorrent";

    /// <summary>Timeout of list, test and grab requests.</summary>
    public static readonly TimeSpan NormalTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Timeout of an interactive search (queries every indexer, can be slow).</summary>
    public static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(185);

    /// <summary>Timeout of a torrent file listing (download redirects plus metadata helper).</summary>
    public static readonly TimeSpan FilesTimeout = TimeSpan.FromSeconds(90);

    private readonly IHttpClientFactory _http;
    private readonly SecretStore _secrets;
    private readonly ILogger<ReleaseService> _log;
    private readonly ReleaseSourceCache? _sources;

    public ReleaseService(IHttpClientFactory http, SecretStore secrets, ILogger<ReleaseService> log, ReleaseSourceCache? sources = null)
    {
        _http = http;
        _secrets = secrets;
        _log = log;
        _sources = sources;
    }

    /// <summary>Radarr client from the saved URL and bound key.</summary>
    public RadarrClient Radarr(bool search = false)
    {
        var c = Plugin.Instance!.Configuration;
        return new RadarrClient(Http(RadarrHttpName, search ? SearchTimeout : NormalTimeout), c.RadarrUrl, Key(SecretStore.RadarrApiKey, c.RadarrUrl, "Radarr"), _sources);
    }

    /// <summary>Sonarr client from the saved URL and bound key.</summary>
    public SonarrClient Sonarr(bool search = false)
    {
        var c = Plugin.Instance!.Configuration;
        return new SonarrClient(Http(SonarrHttpName, search ? SearchTimeout : NormalTimeout), c.SonarrUrl, Key(SecretStore.SonarrApiKey, c.SonarrUrl, "Sonarr"), _sources);
    }

    /// <summary>Radarr client with values typed on the settings page (test, without saving).</summary>
    public RadarrClient RadarrFor(string url, string key)
        => new(Http(RadarrHttpName, NormalTimeout), url, key);

    /// <summary>Sonarr client with values typed on the settings page (test, without saving).</summary>
    public SonarrClient SonarrFor(string url, string key)
        => new(Http(SonarrHttpName, NormalTimeout), url, key);

    /// <summary>Torrent file listing client from the saved Prowlarr URL, helper URL and bound helper token.</summary>
    public ReleaseFilesClient TorrentFiles()
    {
        var c = Plugin.Instance!.Configuration;
        var token = string.IsNullOrWhiteSpace(c.TorrentMetaUrl) ? null : _secrets.GetFor(SecretStore.TorrentMetaToken, c.TorrentMetaUrl);
        return new ReleaseFilesClient(Http(TorrentHttpName, FilesTimeout), c.ProwlarrUrl, c.TorrentMetaUrl, token);
    }

    private HttpClient Http(string name, TimeSpan timeout)
    {
        var http = _http.CreateClient(name);
        http.Timeout = timeout;
        return http;
    }

    private string Key(string name, string url, string service)
    {
        var key = _secrets.GetFor(name, url);
        if (key is null)
        {
            _log.LogWarning("Reco+ params: {Service} API key missing or bound to another URL", service);
            throw new ArrException(Texts.Pack("{0} API key not set", service));
        }

        return key;
    }
}
