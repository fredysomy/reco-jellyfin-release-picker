using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RecoPlus.Data;
using Jellyfin.Plugin.RecoPlus.ReleasePicker;
using Jellyfin.Plugin.RecoPlus.Seerr;
using Jellyfin.Plugin.RecoPlus.Service;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.Api;

/// <summary>Test with the form's values for Radarr or Sonarr.</summary>
public sealed class ArrTestBody
{
    public string? Url { get; set; }

    public string? ApiKey { get; set; }
}

/// <summary>Release chosen in the picker to grab through Radarr or Sonarr.</summary>
public sealed class GrabBody
{
    public string? Guid { get; set; }

    public int IndexerId { get; set; }
}

/// <summary>Release picker lookup or grab target from a Seerr title.</summary>
public sealed class PickerTargetBody
{
    public string? MediaType { get; set; }

    public int TmdbId { get; set; }

    public int SeasonNumber { get; set; }

    public int? EpisodeNumber { get; set; }

    public string? Guid { get; set; }

    public int IndexerId { get; set; }
}

/// <summary>Radarr and Sonarr release picker API. Everything requires an administrator.</summary>
[ApiController]
[Route("RecoPlus")]
public sealed class ReleasesController : RecoControllerBase
{
    private const int MaxGuidLength = 8192;
    private readonly ReleaseService _releases;
    private readonly SecretStore _secrets;
    private readonly RecoService _reco;
    private readonly SeerrService _seerr;
    private readonly ReleaseFilesService _releaseFiles;
    private readonly Microsoft.Extensions.Logging.ILogger<ReleasesController> _log;

    public ReleasesController(ReleaseService releases, SecretStore secrets, RecoService reco, SeerrService seerr,
        ReleaseFilesService releaseFiles, Microsoft.Extensions.Logging.ILogger<ReleasesController> log)
    {
        _releases = releases;
        _secrets = secrets;
        _reco = reco;
        _seerr = seerr;
        _releaseFiles = releaseFiles;
        _log = log;
    }

    /// <summary>Requests a missing title through Seerr so its configured Radarr or Sonarr entry is created.</summary>
    [HttpPost("Releases/Picker/Add")]
    [MaxBody(16 * 1024)]
    [Authorize]
    public async Task<ActionResult> PickerAdd([FromBody] PickerTargetBody body, CancellationToken ct)
    {
        if (body is null || !ValidMedia(body.MediaType) || body.TmdbId <= 0)
        {
            return BadRequest(Msg("invalid values"));
        }

        var me = CurrentUser;
        if (me is null)
        {
            return Unauthorized();
        }

        if (!_seerr.Configured)
        {
            return BadRequest(Msg("requests disabled"));
        }

        var account = _reco.For(me.Value);
        if (account is null || account.SeerrUserId <= 0)
        {
            return BadRequest(Msg("account not linked to Seerr"));
        }

        try
        {
            var requestId = 0;
            try
            {
                requestId = await _seerr.Client().RequestAsync(account.SeerrUserId, body.MediaType!, body.TmdbId, ct).ConfigureAwait(false);
            }
            catch (SeerrException ex) when (ex.Outcome && ex.Status is HttpStatusCode.Conflict or HttpStatusCode.Accepted)
            {
                // The request already exists, or Seerr has nothing new to request. Continue by resolving the Arr item.
            }

            var target = await WaitAndUnmonitorAsync(body.MediaType!, body.TmdbId, ct).ConfigureAwait(false);
            return Ok(new { requested = true, requestId, target, message = L("requested") });
        }
        catch (SeerrException ex) when (ex.Outcome)
        {
            if (ex.Status is HttpStatusCode.Conflict or HttpStatusCode.Accepted)
            {
                return Ok(new { requested = true, requestId = 0, message = L(ex.Packed) });
            }
            return StatusCode(StatusCodes.Status502BadGateway, Msg(ex.Packed));
        }
        catch (SeerrException ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(_log, "Reco+: release picker request to Seerr failed: {Msg}", ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, Msg("Seerr unavailable (the detail is in the server log)"));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, Msg("Seerr unreachable"));
        }
    }

    private async Task<dynamic?> WaitAndUnmonitorAsync(string mediaType, int tmdbId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            var target = await FindAsync(mediaType, tmdbId, ct).ConfigureAwait(false);
            if (target is not null)
            {
                if (mediaType == "movie")
                {
                    await _releases.Radarr().SetMonitoredAsync(target.Id, false, ct).ConfigureAwait(false);
                }
                else
                {
                    await _releases.Sonarr().SetMonitoredAsync(target.Id, false, ct).ConfigureAwait(false);
                }

                return target;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>Finds the configured Radarr or Sonarr item for a Seerr/TMDb title.</summary>
    [HttpGet("Releases/Picker/Lookup")]
    [Authorize]
    public async Task<ActionResult> PickerLookup([FromQuery] string mediaType, [FromQuery] int tmdbId, CancellationToken ct)
    {
        if (!ValidMedia(mediaType) || tmdbId <= 0)
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            var target = await FindAsync(mediaType, tmdbId, ct).ConfigureAwait(false);
            return target is null ? NotFound(Msg("title not found in Radarr or Sonarr")) : Ok(target);
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Returns episodes for a Sonarr season resolved from a Seerr/TMDb title.</summary>
    [HttpGet("Releases/Picker/Episodes")]
    [Authorize]
    public async Task<ActionResult> PickerEpisodes([FromQuery] string mediaType, [FromQuery] int tmdbId, [FromQuery] int seasonNumber, CancellationToken ct)
    {
        if (!ValidMedia(mediaType) || tmdbId <= 0 || seasonNumber < 0 || mediaType != "tv")
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            var target = await FindAsync(mediaType, tmdbId, ct).ConfigureAwait(false);
            return target is null ? NotFound(Msg("title not found in Sonarr"))
                : Ok(await _releases.Sonarr().EpisodesAsync(target.Id, seasonNumber, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Searches Radarr or Sonarr releases for a Seerr/TMDb title.</summary>
    [HttpGet("Releases/Picker/Search")]
    [Authorize]
    public async Task<ActionResult> PickerSearch([FromQuery] string mediaType, [FromQuery] int tmdbId, [FromQuery] int seasonNumber, [FromQuery] int? episodeNumber, CancellationToken ct)
    {
        if (!ValidMedia(mediaType) || tmdbId <= 0 || seasonNumber < 0 || (episodeNumber is int ep && ep <= 0))
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            var target = await FindAsync(mediaType, tmdbId, ct).ConfigureAwait(false);
            if (target is null)
            {
                return NotFound(Msg("title not found in Radarr or Sonarr"));
            }

            var releases = mediaType == "movie"
                ? await _releases.Radarr(search: true).ReleasesAsync(target.Id, ct).ConfigureAwait(false)
                : await _releases.Sonarr(search: true).ReleasesAsync(target.Id, seasonNumber, episodeNumber, ct).ConfigureAwait(false);
            return Ok(releases);
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Grabs a release from the modal picker for a resolved Seerr/TMDb title.</summary>
    [HttpPost("Releases/Picker/Grab")]
    [MaxBody(16 * 1024)]
    [Authorize]
    public async Task<ActionResult> PickerGrab([FromBody] PickerTargetBody body, CancellationToken ct)
    {
        if (body is null || !ValidMedia(body.MediaType) || body.TmdbId <= 0 || string.IsNullOrWhiteSpace(body.Guid)
            || body.Guid.Length > MaxGuidLength || body.IndexerId <= 0)
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            var target = await FindAsync(body.MediaType!, body.TmdbId, ct).ConfigureAwait(false);
            if (target is null)
            {
                return NotFound(Msg("title not found in Radarr or Sonarr"));
            }

            if (body.MediaType == "movie")
            {
                await _releases.Radarr().GrabAsync(body.Guid.Trim(), body.IndexerId, ct).ConfigureAwait(false);
            }
            else
            {
                await _releases.Sonarr().GrabAsync(body.Guid.Trim(), body.IndexerId, ct).ConfigureAwait(false);
            }

            return Ok(new { ok = true });
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Lists the files inside a torrent release from a recent picker search.</summary>
    [HttpPost("Releases/Picker/Files")]
    [MaxBody(16 * 1024)]
    [Authorize]
    public async Task<ActionResult> PickerFiles([FromBody] GrabBody body, CancellationToken ct)
    {
        if (!ValidGrab(body))
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            return Ok(await _releaseFiles.FilesAsync(body.Guid!.Trim(), body.IndexerId, ct).ConfigureAwait(false));
        }
        catch (ReleaseFilesException ex)
        {
            return StatusCode((int)ex.Status, Msg(ex.Packed));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    private async Task<dynamic?> FindAsync(string mediaType, int tmdbId, CancellationToken ct)
    {
        if (mediaType == "movie")
        {
            var movie = (await _releases.Radarr().MoviesAsync(ct).ConfigureAwait(false)).FirstOrDefault(x => x.TmdbId == tmdbId);
            return movie is null ? null : new { Id = movie.Id, service = "radarr", title = movie.Title, year = movie.Year, hasFile = movie.HasFile, file = movie.File, size = movie.Size };
        }

        var series = (await _releases.Sonarr().SeriesAsync(ct).ConfigureAwait(false)).FirstOrDefault(x => x.TmdbId == tmdbId);
        return series is null ? null : new { Id = series.Id, service = "sonarr", title = series.Title, year = series.Year, seasons = series.Seasons };
    }

    private static bool ValidMedia(string? mediaType) => mediaType is "movie" or "tv";

    /// <summary>Saved URLs and API key states of Radarr and Sonarr (never the keys).</summary>
    [HttpGet("Releases/Status")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Status()
    {
        var c = Plugin.Instance!.Configuration;
        return Ok(new
        {
            radarr = new { url = c.RadarrUrl, apiKey = SecretState(SecretStore.RadarrApiKey, c.RadarrUrl) },
            sonarr = new { url = c.SonarrUrl, apiKey = SecretState(SecretStore.SonarrApiKey, c.SonarrUrl) },
            torrentMeta = new { url = c.TorrentMetaUrl, apiKey = SecretState(SecretStore.TorrentMetaToken, c.TorrentMetaUrl) },
        });
    }

    private string SecretState(string name, string url)
        => L(_secrets.BoundElsewhere(name, url) ? Texts.Pack("set for another address: enter it again") : _secrets.Describe(name));

    /// <summary>Tests Radarr with the values typed on the page (without saving them).</summary>
    [HttpPost("Releases/Radarr/Test")]
    [MaxBody(16 * 1024)]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> TestRadarr([FromBody] ArrTestBody body, CancellationToken ct)
        => TestAsync("Radarr", SecretStore.RadarrApiKey, Plugin.Instance!.Configuration.RadarrUrl, false, body, ct);

    /// <summary>Tests Sonarr with the values typed on the page (without saving them).</summary>
    [HttpPost("Releases/Sonarr/Test")]
    [MaxBody(16 * 1024)]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> TestSonarr([FromBody] ArrTestBody body, CancellationToken ct)
        => TestAsync("Sonarr", SecretStore.SonarrApiKey, Plugin.Instance!.Configuration.SonarrUrl, true, body, ct);

    private async Task<ActionResult> TestAsync(string service, string secretName, string savedUrl, bool sonarr, ArrTestBody body, CancellationToken ct)
    {
        if ((body.Url?.Length ?? 0) > 2048 || (body.ApiKey?.Length ?? 0) > 2048)
        {
            return Ok(new { ok = false, message = L("value too long") });
        }

        var url = string.IsNullOrWhiteSpace(body.Url) ? savedUrl : body.Url.Trim();
        var key = string.IsNullOrWhiteSpace(body.ApiKey) ? _secrets.GetFor(secretName, url) : body.ApiKey.Trim();
        if (key is null && _secrets.Get(secretName) is not null)
        {
            return Ok(new { ok = false, message = L("new URL: also enter the key (the saved key is only sent to the saved URL)") });
        }

        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
        {
            return Ok(new { ok = false, message = L("Missing URL or key") });
        }

        try
        {
            ArrClient client = sonarr ? _releases.SonarrFor(url, key) : _releases.RadarrFor(url, key);
            var version = await client.VersionAsync(ct).ConfigureAwait(false);
            return Ok(new { ok = true, message = Texts.T("connected to {0} v{1}", Lang, service, version) });
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is ArrException or HttpRequestException or TaskCanceledException)
        {
            return Ok(new { ok = false, message = L(ex is ArrException a ? a.Packed : "no response (URL unreachable from the Jellyfin server?)") });
        }
    }

    /// <summary>Radarr movies (missing files first, newest added first).</summary>
    [HttpGet("Releases/Radarr/Movies")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> RadarrMovies(CancellationToken ct)
    {
        try
        {
            return Ok(await _releases.Radarr().MoviesAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Radarr interactive search for one movie.</summary>
    [HttpGet("Releases/Radarr/Releases")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> RadarrReleases([FromQuery] int movieId, CancellationToken ct)
    {
        if (movieId <= 0)
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            return Ok(await _releases.Radarr(search: true).ReleasesAsync(movieId, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Grabs a Radarr release from its search cache.</summary>
    [HttpPost("Releases/Radarr/Grab")]
    [MaxBody(16 * 1024)]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> RadarrGrab([FromBody] GrabBody body, CancellationToken ct)
    {
        if (!ValidGrab(body))
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            await _releases.Radarr().GrabAsync(body.Guid!.Trim(), body.IndexerId, ct).ConfigureAwait(false);
            return Ok(new { ok = true });
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Sonarr series with their seasons.</summary>
    [HttpGet("Releases/Sonarr/Series")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> SonarrSeries(CancellationToken ct)
    {
        try
        {
            return Ok(await _releases.Sonarr().SeriesAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Sonarr episodes of one season (optional episode selection in the picker).</summary>
    [HttpGet("Releases/Sonarr/Episodes")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> SonarrEpisodes([FromQuery] int seriesId, [FromQuery] int seasonNumber, CancellationToken ct)
    {
        if (seriesId <= 0 || seasonNumber < 0)
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            return Ok(await _releases.Sonarr().EpisodesAsync(seriesId, seasonNumber, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Sonarr interactive search for a season, optionally narrowed to one episode.</summary>
    [HttpGet("Releases/Sonarr/Releases")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> SonarrReleases([FromQuery] int seriesId, [FromQuery] int seasonNumber, [FromQuery] int? episodeNumber, CancellationToken ct)
    {
        if (seriesId <= 0 || seasonNumber < 0 || (episodeNumber is int ep && ep <= 0))
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            return Ok(await _releases.Sonarr(search: true).ReleasesAsync(seriesId, seasonNumber, episodeNumber, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    /// <summary>Grabs a Sonarr release from its search cache.</summary>
    [HttpPost("Releases/Sonarr/Grab")]
    [MaxBody(16 * 1024)]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> SonarrGrab([FromBody] GrabBody body, CancellationToken ct)
    {
        if (!ValidGrab(body))
        {
            return BadRequest(Msg("invalid values"));
        }

        try
        {
            await _releases.Sonarr().GrabAsync(body.Guid!.Trim(), body.IndexerId, ct).ConfigureAwait(false);
            return Ok(new { ok = true });
        }
        catch (Exception ex) when (CallFailed(ex, ct))
        {
            return Failed(ex);
        }
    }

    private static bool ValidGrab(GrabBody? body)
        => body is not null && !string.IsNullOrWhiteSpace(body.Guid) && body.Guid.Length <= MaxGuidLength && body.IndexerId > 0;

    private static bool CallFailed(Exception ex, CancellationToken ct)
        => !ct.IsCancellationRequested && ex is ArrException or HttpRequestException or TaskCanceledException or JsonException or IOException;

    private ActionResult Failed(Exception ex)
    {
        var text = ex is ArrException a ? a.Packed
            : ex is TaskCanceledException or HttpRequestException ? "no response (URL unreachable from the Jellyfin server?)"
            : "call failed";
        return StatusCode(StatusCodes.Status502BadGateway, Msg(text));
    }
}
