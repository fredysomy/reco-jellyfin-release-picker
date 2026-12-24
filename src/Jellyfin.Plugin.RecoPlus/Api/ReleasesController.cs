using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RecoPlus.Data;
using Jellyfin.Plugin.RecoPlus.ReleasePicker;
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

/// <summary>Radarr and Sonarr release picker API. Everything requires an administrator.</summary>
[ApiController]
[Route("RecoPlus")]
public sealed class ReleasesController : RecoControllerBase
{
    private readonly ReleaseService _releases;
    private readonly SecretStore _secrets;

    public ReleasesController(ReleaseService releases, SecretStore secrets)
    {
        _releases = releases;
        _secrets = secrets;
    }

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
        => body is not null && !string.IsNullOrWhiteSpace(body.Guid) && body.Guid.Length <= 2048 && body.IndexerId > 0;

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
