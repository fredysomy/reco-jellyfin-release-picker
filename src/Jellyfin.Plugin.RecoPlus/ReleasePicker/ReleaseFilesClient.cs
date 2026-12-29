using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>
/// Resolves the files inside a torrent release: follows the indexer download URL (Prowlarr host rewritten), parses a
/// .torrent file when one is returned, or asks the torrent metadata helper with the magnet link / info hash.
/// </summary>
public sealed class ReleaseFilesClient
{
    private const int MaxRedirects = 4;
    private const long MaxTorrentBytes = 10 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly string? _prowlarrUrl;
    private readonly string? _metaUrl;
    private readonly string? _metaToken;

    private static readonly Regex MagnetInText = new(@"magnet:\?[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public ReleaseFilesClient(HttpClient http, string? prowlarrUrl, string? metaUrl, string? metaToken)
    {
        _http = http;
        _prowlarrUrl = prowlarrUrl;
        _metaUrl = metaUrl;
        _metaToken = metaToken;
    }

    /// <summary>Lists the files of a release whose source was remembered by a recent search.</summary>
    public async Task<ReleaseFilesResult> ResolveAsync(ReleaseSource source, CancellationToken ct)
    {
        var magnet = source.MagnetUrl;
        var infoHash = source.InfoHash;
        if (!string.IsNullOrWhiteSpace(source.DownloadUrl))
        {
            var fetched = await FetchDownloadAsync(source.DownloadUrl!, infoHash, ct).ConfigureAwait(false);
            if (fetched.Torrent is not null)
            {
                return fetched.Torrent;
            }

            magnet = fetched.Magnet ?? magnet;
            infoHash = fetched.InfoHash ?? infoHash;
        }

        return await FromHelperAsync(magnet, infoHash, ct).ConfigureAwait(false);
    }

    /// <summary>Rewrites a Prowlarr download URL to the configured Prowlarr address.</summary>
    internal static string RewriteDownloadUrl(string rawUrl, string? prowlarrUrl)
    {
        if (!Uri.TryCreate((rawUrl ?? string.Empty).Trim(), UriKind.Absolute, out var uri))
        {
            return rawUrl ?? string.Empty;
        }

        if (!string.Equals(uri.Host, "prowlarr", StringComparison.OrdinalIgnoreCase))
        {
            return uri.ToString();
        }

        if (!TryHttpBase(prowlarrUrl, out var prowlarr))
        {
            return uri.ToString();
        }

        var builder = new UriBuilder(uri)
        {
            Scheme = prowlarr.Scheme,
            Host = prowlarr.Host,
            Port = prowlarr.IsDefaultPort ? -1 : prowlarr.Port,
        };
        return builder.Uri.ToString();
    }

    private static bool TryHttpBase(string? value, out Uri uri)
    {
        if (Uri.TryCreate((value ?? string.Empty).Trim().TrimEnd('/') + "/", UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private async Task<FetchedSource> FetchDownloadAsync(string rawUrl, string? knownHash, CancellationToken ct)
    {
        var current = RewriteDownloadUrl(rawUrl, _prowlarrUrl);
        for (var attempt = 0; ; attempt++)
        {
            if (!Uri.TryCreate(current, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ReleaseFilesException("indexer download URL is not http(s)");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await SendAsync(request, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code is >= 300 and < 400)
            {
                var location = response.Headers.Location?.OriginalString;
                if (string.IsNullOrWhiteSpace(location))
                {
                    throw new ReleaseFilesException("indexer download redirect has no location");
                }

                if (location.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
                {
                    return new FetchedSource(null, location, TorrentMeta.MagnetHash(location) ?? knownHash);
                }

                if (attempt >= MaxRedirects)
                {
                    throw new ReleaseFilesException("too many redirects fetching .torrent");
                }

                current = RewriteDownloadUrl(new Uri(uri, location).AbsoluteUri, _prowlarrUrl);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new ReleaseFilesException(Texts.Pack("indexer download returned HTTP {0}", code));
            }

            var body = await ReadBoundedAsync(response, MaxTorrentBytes, "torrent response too large", ct).ConfigureAwait(false);
            if (LooksLikeTorrent(response, body))
            {
                return new FetchedSource(TorrentMeta.FromTorrent(body), null, knownHash);
            }

            var text = Encoding.UTF8.GetString(body, 0, Math.Min(body.Length, 4000));
            var match = MagnetInText.Match(text);
            if (match.Success)
            {
                return new FetchedSource(null, match.Value, TorrentMeta.MagnetHash(match.Value) ?? knownHash);
            }

            throw new ReleaseFilesException("indexer did not return a .torrent file or magnet link");
        }
    }

    private static bool LooksLikeTorrent(HttpResponseMessage response, byte[] body)
    {
        var type = (response.Content.Headers.ContentType?.MediaType ?? string.Empty).ToLowerInvariant();
        return type.Contains("bittorrent", StringComparison.Ordinal)
            || type == "application/octet-stream"
            || (body.Length > 0 && body[0] == 0x64);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ReleaseFilesException("torrent download timed out");
        }
        catch (HttpRequestException)
        {
            throw new ReleaseFilesException("indexer download unreachable");
        }
    }

    private async Task<ReleaseFilesResult> FromHelperAsync(string? magnet, string? infoHash, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(magnet) && string.IsNullOrWhiteSpace(infoHash))
        {
            throw new ReleaseFilesException("Release has no magnet or info hash", HttpStatusCode.NotFound);
        }

        if (string.IsNullOrWhiteSpace(_metaUrl))
        {
            throw new ReleaseFilesException("Torrent metadata helper is not configured");
        }

        if (!TryHttpBase(_metaUrl, out var baseUri))
        {
            throw new ReleaseFilesException("Invalid torrent metadata helper URL");
        }

        var payload = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(magnet))
        {
            payload["magnet"] = magnet!;
        }

        if (!string.IsNullOrWhiteSpace(infoHash))
        {
            payload["infoHash"] = infoHash!;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "api/torrent-files"));
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        if (!string.IsNullOrWhiteSpace(_metaToken))
        {
            request.Headers.TryAddWithoutValidation("X-Meta-Token", _metaToken!.Trim());
        }

        string text;
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var bytes = await ReadBoundedAsync(response, MaxTorrentBytes, "metadata helper response too large", ct).ConfigureAwait(false);
            text = Encoding.UTF8.GetString(bytes);
            if (!response.IsSuccessStatusCode)
            {
                throw HelperError(response.StatusCode, text);
            }
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ReleaseFilesException("torrent metadata helper timed out", HttpStatusCode.GatewayTimeout);
        }
        catch (HttpRequestException)
        {
            throw new ReleaseFilesException("torrent metadata helper unreachable");
        }

        return ParseHelper(text, magnet, infoHash);
    }

    private static ReleaseFilesException HelperError(HttpStatusCode status, string text)
    {
        var message = text;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
            {
                message = error.GetString() ?? message;
            }
        }
        catch (JsonException)
        {
            // not JSON: keep the raw text as the error message
        }

        message = message.Trim();
        if (message.Length == 0)
        {
            message = Texts.Pack("metadata helper HTTP {0}", (int)status);
        }

        if (message.Length > 500)
        {
            message = message[..500];
        }

        return new ReleaseFilesException(message, status == HttpStatusCode.GatewayTimeout ? HttpStatusCode.GatewayTimeout : HttpStatusCode.BadGateway);
    }

    private static ReleaseFilesResult ParseHelper(string text, string? magnet, string? infoHash)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException();
            }

            var files = new List<TorrentFileItem>();
            if (root.TryGetProperty("files", out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var path = item.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? string.Empty : string.Empty;
                    var size = item.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : 0L;
                    files.Add(new TorrentFileItem { Path = path, Size = size });
                }
            }

            var source = Str(root, "source");
            var hash = Str(root, "infoHash");
            var result = TorrentMeta.Build(files, source.Length > 0 ? source : "qbittorrent", hash.Length > 0 ? hash : infoHash ?? TorrentMeta.MagnetHash(magnet));
            if (root.TryGetProperty("cached", out var cached) && cached.ValueKind == JsonValueKind.True)
            {
                result.Cached = true;
            }

            return result;
        }
        catch (JsonException)
        {
            throw new ReleaseFilesException("metadata helper returned invalid JSON");
        }
    }

    private static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, long maxBytes, string tooLargeKey, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long length && length > maxBytes)
        {
            throw new ReleaseFilesException(tooLargeKey);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new System.IO.MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new ReleaseFilesException(tooLargeKey);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private sealed class FetchedSource
    {
        public FetchedSource(ReleaseFilesResult? torrent, string? magnet, string? infoHash)
        {
            Torrent = torrent;
            Magnet = magnet;
            InfoHash = infoHash;
        }

        public ReleaseFilesResult? Torrent { get; }

        public string? Magnet { get; }

        public string? InfoHash { get; }
    }
}
