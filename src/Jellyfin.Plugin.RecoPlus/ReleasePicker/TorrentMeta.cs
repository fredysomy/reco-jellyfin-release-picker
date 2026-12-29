using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>One path and size read from a torrent before normalization.</summary>
internal sealed class TorrentFileItem
{
    public string Path { get; init; } = string.Empty;

    public long Size { get; init; }
}

/// <summary>Magnet info hash extraction, bencode decoding and file normalization for torrent listings.</summary>
internal static class TorrentMeta
{
    private const int MaxFiles = 20_000;
    private const int MaxPathLength = 2048;

    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".mov", ".m4v", ".ts", ".m2ts", ".webm", ".wmv", ".flv", ".mpg", ".mpeg", ".vob", ".divx", ".ogm",
    };

    private static readonly HashSet<string> SubtitleExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".sub", ".ass", ".ssa", ".vtt", ".idx", ".sup",
    };

    private static readonly Regex Btih = new(@"xt=urn:btih:([A-Za-z0-9]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Info hash carried by a magnet link (40 hex or 32 base32 characters), null when absent.</summary>
    internal static string? MagnetHash(string? magnet)
    {
        var match = Btih.Match(magnet ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }

        var value = match.Groups[1].Value;
        if (value.Length == 40 && value.All(Uri.IsHexDigit))
        {
            return value.ToLowerInvariant();
        }

        if (value.Length == 32)
        {
            return Base32ToHex(value);
        }

        return value.Length == 64 && value.All(Uri.IsHexDigit) ? value.ToLowerInvariant() : null;
    }

    private static string? Base32ToHex(string value)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var hex = new StringBuilder(40);
        var buffer = 0;
        var bits = 0;
        foreach (var ch in value.ToUpperInvariant())
        {
            var index = Alphabet.IndexOf(ch);
            if (index < 0)
            {
                return null;
            }

            buffer = (buffer << 5) | index;
            bits += 5;
            while (bits >= 4)
            {
                bits -= 4;
                hex.Append("0123456789abcdef"[(buffer >> bits) & 15]);
            }

            buffer &= (1 << bits) - 1;
        }

        return bits == 0 && hex.Length == 40 ? hex.ToString() : null;
    }

    /// <summary>Parses a .torrent file into a normalized file listing.</summary>
    internal static ReleaseFilesResult FromTorrent(byte[] data)
    {
        object? root;
        byte[]? infoRaw;
        try
        {
            root = BencodeReader.Decode(data, out infoRaw);
        }
        catch (FormatException)
        {
            throw new ReleaseFilesException("invalid torrent file");
        }

        if (root is not Dictionary<string, object?> rootDict || !rootDict.TryGetValue("info", out var infoObj) || infoObj is not Dictionary<string, object?> info)
        {
            throw new ReleaseFilesException("torrent has no info dictionary");
        }

        var name = Utf8(info, "name.utf-8") ?? Utf8(info, "name") ?? "torrent";
        var files = new List<TorrentFileItem>();
        if (info.TryGetValue("files", out var filesObj) && filesObj is List<object?> list)
        {
            foreach (var entry in list)
            {
                if (entry is not Dictionary<string, object?> file)
                {
                    continue;
                }

                var parts = PathParts(file);
                if (parts.Count == 0)
                {
                    continue;
                }

                var size = file.TryGetValue("length", out var len) && len is long l ? l : 0L;
                files.Add(new TorrentFileItem { Path = name + "/" + string.Join("/", parts), Size = Math.Max(0, size) });
                if (files.Count >= MaxFiles)
                {
                    break;
                }
            }
        }
        else if (info.TryGetValue("length", out var lengthObj) && lengthObj is long length)
        {
            files.Add(new TorrentFileItem { Path = name, Size = Math.Max(0, length) });
        }
        else
        {
            throw new ReleaseFilesException("torrent has no files");
        }

        if (files.Count == 0)
        {
            throw new ReleaseFilesException("torrent has no files");
        }

        var infoHash = infoRaw is { Length: > 0 } ? Convert.ToHexString(SHA1.HashData(infoRaw)).ToLowerInvariant() : null;
        return Build(files, "torrent", infoHash);
    }

    private static string? Utf8(Dictionary<string, object?> dict, string key)
        => dict.TryGetValue(key, out var value) && value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static List<string> PathParts(Dictionary<string, object?> file)
    {
        var key = file.ContainsKey("path.utf-8") ? "path.utf-8" : "path";
        if (!file.TryGetValue(key, out var value) || value is not List<object?> list)
        {
            return new List<string>();
        }

        var parts = new List<string>();
        foreach (var item in list)
        {
            if (item is byte[] bytes)
            {
                var part = Encoding.UTF8.GetString(bytes);
                if (part.Length > 0)
                {
                    parts.Add(part);
                }
            }
        }

        return parts;
    }

    /// <summary>Normalizes, flags and sorts a file list, computing the totals.</summary>
    internal static ReleaseFilesResult Build(IEnumerable<TorrentFileItem> files, string source, string? infoHash)
    {
        var normalized = new List<ReleaseFileEntry>();
        foreach (var file in files.Take(MaxFiles))
        {
            var path = (file.Path ?? string.Empty).Trim();
            if (path.Length == 0)
            {
                continue;
            }

            if (path.Length > MaxPathLength)
            {
                path = path[..MaxPathLength];
            }

            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            normalized.Add(new ReleaseFileEntry
            {
                Path = path,
                Size = Math.Max(0, file.Size),
                IsVideo = VideoExts.Contains(ext),
                IsSubtitle = SubtitleExts.Contains(ext),
            });
        }

        normalized.Sort((a, b) =>
        {
            var cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Path, b.Path);
        });
        var total = 0L;
        foreach (var file in normalized)
        {
            total = file.Size > long.MaxValue - total ? long.MaxValue : total + file.Size;
        }

        return new ReleaseFilesResult
        {
            Supported = true,
            Source = source,
            InfoHash = string.IsNullOrWhiteSpace(infoHash) ? null : infoHash,
            Files = normalized,
            FileCount = normalized.Count,
            TotalSize = total,
        };
    }
}

/// <summary>Minimal bounded bencode decoder (integers, byte strings, lists, dictionaries).</summary>
internal sealed class BencodeReader
{
    private const int MaxDepth = 100;
    private const int MaxNodes = 500_000;
    private readonly byte[] _data;
    private int _pos;
    private int _nodes;

    private byte[]? _infoRaw;

    private BencodeReader(byte[] data) => _data = data;

    internal static object? Decode(byte[] data) => Decode(data, out _);

    internal static object? Decode(byte[] data, out byte[]? infoRaw)
    {
        var reader = new BencodeReader(data);
        var root = reader.Parse(0);
        infoRaw = reader._infoRaw;
        return root;
    }

    private object? Parse(int depth)
    {
        if (depth > MaxDepth)
        {
            throw new FormatException();
        }

        if (++_nodes > MaxNodes)
        {
            throw new FormatException();
        }

        if (_pos >= _data.Length)
        {
            throw new FormatException();
        }

        var token = _data[_pos];
        if (token == 0x69)
        {
            return ParseInteger();
        }

        if (token == 0x6c)
        {
            return ParseList(depth);
        }

        if (token == 0x64)
        {
            return ParseDict(depth);
        }

        if (token is >= 0x30 and <= 0x39)
        {
            return ParseBytes();
        }

        throw new FormatException();
    }

    private long ParseInteger()
    {
        _pos++;
        var end = Array.IndexOf(_data, (byte)0x65, _pos);
        if (end < 0 || end - _pos > 24)
        {
            throw new FormatException();
        }

        var text = Encoding.ASCII.GetString(_data, _pos, end - _pos);
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException();
        }

        _pos = end + 1;
        return value;
    }

    private List<object?> ParseList(int depth)
    {
        _pos++;
        var list = new List<object?>();
        while (_pos < _data.Length && _data[_pos] != 0x65)
        {
            list.Add(Parse(depth + 1));
        }

        if (_pos >= _data.Length)
        {
            throw new FormatException();
        }

        _pos++;
        return list;
    }

    private Dictionary<string, object?> ParseDict(int depth)
    {
        _pos++;
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (_pos < _data.Length && _data[_pos] != 0x65)
        {
            if (Parse(depth + 1) is not byte[] keyBytes)
            {
                throw new FormatException();
            }

            var key = Encoding.UTF8.GetString(keyBytes);
            var valueStart = _pos;
            var value = Parse(depth + 1);
            if (depth == 0 && key == "info")
            {
                _infoRaw = _data[valueStart.._pos];
            }

            dict[key] = value;
        }

        if (_pos >= _data.Length)
        {
            throw new FormatException();
        }

        _pos++;
        return dict;
    }

    private byte[] ParseBytes()
    {
        var colon = Array.IndexOf(_data, (byte)0x3a, _pos);
        if (colon < 0)
        {
            throw new FormatException();
        }

        var lengthText = Encoding.ASCII.GetString(_data, _pos, colon - _pos);
        if (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length < 0 || colon + 1 + (long)length > _data.Length)
        {
            throw new FormatException();
        }

        var start = colon + 1;
        _pos = start + length;
        return _data[start.._pos];
    }
}
