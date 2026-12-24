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
