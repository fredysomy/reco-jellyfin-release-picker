using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Radarr or Sonarr error with a readable, translatable message (never the API key).</summary>
public sealed class ArrException : Exception
{
    /// <summary>Error of a call to Radarr or Sonarr.</summary>
    /// <param name="packed">Packed message (<see cref="Texts.Pack"/>); <see cref="Exception.Message"/> is its English rendering (log).</param>
    /// <param name="status">HTTP code, if any.</param>
    public ArrException(string packed, HttpStatusCode? status = null)
        : base(Texts.Render(packed, "en"))
    {
        Packed = packed;
        Status = status;
    }

    /// <summary>Packed message, to render in the reader's language.</summary>
    public string Packed { get; }

    /// <summary>HTTP code, if any.</summary>
    public HttpStatusCode? Status { get; }

    /// <summary>Message of an error to show: packed for an Arr error, as is otherwise.</summary>
    public static string TextOf(Exception ex) => ex is ArrException a ? a.Packed : ex.Message;
}

/// <summary>
/// Shared HTTP access to an « *arr » service (Radarr, Sonarr): API v3, X-Api-Key header, no redirect followed, bounded
/// response, JSON checked. Does not depend on Jellyfin: testable alone.
/// </summary>
public abstract class ArrClient
{
    /// <summary>Largest size of a Radarr or Sonarr answer (a list of movies or series can weigh a few MB).</summary>
    public const long MaxResponseBytes = 32 * 1024 * 1024;

    /// <summary>Longest text kept from an external title or label.</summary>
    public const int MaxText = 500;

    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly string _key;
    private readonly string _name;

    protected ArrClient(HttpClient http, string baseUrl, string apiKey, string name)
    {
        if (!Uri.TryCreate((baseUrl ?? string.Empty).Trim().TrimEnd('/') + "/", UriKind.Absolute, out var b)
            || (b.Scheme != Uri.UriSchemeHttp && b.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArrException(Texts.Pack("Invalid {0} URL (expected: http(s)://host:port)", name));
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArrException(Texts.Pack("{0} API key not set", name));
        }

        _http = http;
        _base = b;
        _key = apiKey.Trim();
        _name = name;
    }

    /// <summary>Version of the service (also checks the URL and key: /api/v3/system/status).</summary>
    public async Task<string> VersionAsync(CancellationToken ct)
        => ArrJson.Str(await GetJsonAsync("api/v3/system/status", ct).ConfigureAwait(false), "version");

    protected async Task<JsonElement> GetJsonAsync(string path, CancellationToken ct)
    {
        var body = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new ArrException(Texts.Pack("non-JSON response on {0} (wrong URL?)", path.Split('?')[0]));
        }
    }

    protected Task PostJsonAsync(string path, object payload, CancellationToken ct)
        => SendAsync(HttpMethod.Post, path, payload, ct);

    protected Task PutJsonAsync(string path, object payload, CancellationToken ct)
        => SendAsync(HttpMethod.Put, path, payload, ct);

    private async Task<string> SendAsync(HttpMethod method, string path, object? payload, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, new Uri(_base, path.TrimStart('/')));
        req.Headers.Add("X-Api-Key", _key);
        if (payload is not null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        }

        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if ((int)res.StatusCode is >= 300 and < 400)
        {
            var to = res.Headers.Location is { } l ? (l.IsAbsoluteUri ? l.GetLeftPart(UriPartial.Path) : l.OriginalString.Split('?')[0]) : "?";
            if (to.Length > MaxText)
            {
                to = to[..MaxText];
            }

            throw new ArrException(Texts.Pack("{0} redirects to {1}: save this address as the {0} URL", _name, to), res.StatusCode);
        }

        if (!res.IsSuccessStatusCode)
        {
            throw new ArrException(Texts.Pack("{0} answered {1} on {2}", _name, (int)res.StatusCode, path.Split('?')[0]), res.StatusCode);
        }

        return await ReadBoundedAsync(res, ct).ConfigureAwait(false);
    }

    private async Task<string> ReadBoundedAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.Content.Headers.ContentLength is > MaxResponseBytes)
        {
            throw new ArrException(Texts.Pack("{0} response too large", _name));
        }

        await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                throw new ArrException(Texts.Pack("{0} response too large", _name));
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
