using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Where a release from a recent search can be downloaded (kept server-side, never sent to the browser).</summary>
public sealed class ReleaseSource
{
    /// <summary>Release protocol (torrent or usenet).</summary>
    public string? Protocol { get; init; }

    /// <summary>Indexer download URL, if any.</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>Magnet link, if any.</summary>
    public string? MagnetUrl { get; init; }

    /// <summary>BitTorrent info hash, if any.</summary>
    public string? InfoHash { get; init; }

    /// <summary>When this source was remembered.</summary>
    public DateTime CreatedUtc { get; init; }
}

/// <summary>Bounded cache of release download sources populated by interactive searches, valid 15 minutes.</summary>
public sealed class ReleaseSourceCache
{
    /// <summary>How long a search result stays usable for the file listing.</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);

    private const int MaxEntries = 10_000;
    private readonly object _lock = new();
    private readonly Dictionary<string, ReleaseSource> _sources = new(StringComparer.Ordinal);

    /// <summary>Remembers the download source of every mapped release that has one.</summary>
    public void Remember(IEnumerable<ReleaseEntry> releases)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            Prune(now);
            foreach (var release in releases)
            {
                _sources[Key(release.Guid, release.IndexerId)] = new ReleaseSource
                {
                    Protocol = release.Protocol,
                    DownloadUrl = release.DownloadUrl,
                    MagnetUrl = release.MagnetUrl,
                    InfoHash = release.InfoHash,
                    CreatedUtc = now,
                };
            }

            while (_sources.Count > MaxEntries)
            {
                var oldest = _sources.OrderBy(x => x.Value.CreatedUtc).First().Key;
                _sources.Remove(oldest);
            }
        }
    }

    /// <summary>Finds the source remembered for a release, null when missing or expired.</summary>
    public bool TryGet(string? guid, int indexerId, out ReleaseSource source)
    {
        var key = Key(guid ?? string.Empty, indexerId);
        lock (_lock)
        {
            if (_sources.TryGetValue(key, out var found) && DateTime.UtcNow - found.CreatedUtc <= Ttl)
            {
                source = found;
                return true;
            }

            _sources.Remove(key);
            source = null!;
            return false;
        }
    }

    private void Prune(DateTime now)
    {
        foreach (var expired in _sources.Where(x => now - x.Value.CreatedUtc > Ttl).Select(x => x.Key).ToList())
        {
            _sources.Remove(expired);
        }
    }

    private static string Key(string guid, int indexerId) => guid + "|" + indexerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
