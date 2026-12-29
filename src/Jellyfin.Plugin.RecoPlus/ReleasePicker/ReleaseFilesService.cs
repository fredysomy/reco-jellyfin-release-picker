using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Lists release files from the search source cache, with a bounded one-hour result cache.</summary>
public sealed class ReleaseFilesService
{
    private const int MaxResults = 128;
    private static readonly TimeSpan ResultTtl = TimeSpan.FromHours(1);
    private readonly ReleaseSourceCache _sources;
    private readonly Func<ReleaseFilesClient> _client;
    private readonly object _lock = new();
    private readonly Dictionary<string, CachedResult> _cache = new(StringComparer.Ordinal);

    public ReleaseFilesService(ReleaseSourceCache sources, ReleaseService releases)
        : this(sources, () => releases.TorrentFiles())
    {
    }

    internal ReleaseFilesService(ReleaseSourceCache sources, Func<ReleaseFilesClient> client)
    {
        _sources = sources;
        _client = client;
    }

    /// <summary>Lists the files of a release from a recent search; 410-shaped error when the search expired.</summary>
    public async Task<ReleaseFilesResult> FilesAsync(string guid, int indexerId, CancellationToken ct)
    {
        if (!_sources.TryGet(guid, indexerId, out var source))
        {
            throw new ReleaseFilesException("Search results expired; search again", HttpStatusCode.Gone);
        }

        if (!string.IsNullOrWhiteSpace(source.Protocol) && !string.Equals(source.Protocol, "torrent", StringComparison.OrdinalIgnoreCase))
        {
            return new ReleaseFilesResult
            {
                Supported = false,
                Protocol = source.Protocol,
                Reason = "File lists are only available for torrent releases (usenet NZB files are not parsed).",
            };
        }

        var key = string.IsNullOrWhiteSpace(source.InfoHash) ? guid + "|" + indexerId : source.InfoHash!;
        if (TryCached(key, out var cached))
        {
            return cached;
        }

        var result = await _client().ResolveAsync(source, ct).ConfigureAwait(false);
        Store(key, result);
        return result;
    }

    private bool TryCached(string key, out ReleaseFilesResult result)
    {
        lock (_lock)
        {
            Prune();
            if (_cache.TryGetValue(key, out var found))
            {
                result = Copy(found.Result, true);
                return true;
            }
        }

        result = null!;
        return false;
    }

    private void Store(string key, ReleaseFilesResult result)
    {
        lock (_lock)
        {
            Prune();
            _cache[key] = new CachedResult { Result = Copy(result, result.Cached), CreatedUtc = DateTime.UtcNow };
            while (_cache.Count > MaxResults)
            {
                var oldest = _cache.OrderBy(x => x.Value.CreatedUtc).First().Key;
                _cache.Remove(oldest);
            }
        }
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var expired in _cache.Where(x => now - x.Value.CreatedUtc > ResultTtl).Select(x => x.Key).ToList())
        {
            _cache.Remove(expired);
        }
    }

    private static ReleaseFilesResult Copy(ReleaseFilesResult result, bool? cached) => new()
    {
        Supported = result.Supported,
        Source = result.Source,
        Reason = result.Reason,
        Protocol = result.Protocol,
        InfoHash = result.InfoHash,
        Files = result.Files,
        FileCount = result.FileCount,
        TotalSize = result.TotalSize,
        Cached = cached,
    };

    private sealed class CachedResult
    {
        public ReleaseFilesResult Result { get; init; } = new();

        public DateTime CreatedUtc { get; init; }
    }
}
