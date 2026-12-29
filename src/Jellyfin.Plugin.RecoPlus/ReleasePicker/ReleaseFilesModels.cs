using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>One file inside a torrent.</summary>
public sealed class ReleaseFileEntry
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("isVideo")]
    public bool IsVideo { get; set; }

    [JsonPropertyName("isSubtitle")]
    public bool IsSubtitle { get; set; }
}

/// <summary>Answer of the release file listing (torrent file list, or unsupported protocol).</summary>
public sealed class ReleaseFilesResult
{
    [JsonPropertyName("supported")]
    public bool Supported { get; set; } = true;

    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }

    [JsonPropertyName("protocol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Protocol { get; set; }

    [JsonPropertyName("infoHash")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InfoHash { get; set; }

    [JsonPropertyName("files")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ReleaseFileEntry>? Files { get; set; }

    [JsonPropertyName("fileCount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FileCount { get; set; }

    [JsonPropertyName("totalSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TotalSize { get; set; }

    [JsonPropertyName("cached")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Cached { get; set; }
}

/// <summary>Error while listing the files of a release, with the HTTP status to answer.</summary>
public sealed class ReleaseFilesException : Exception
{
    /// <summary>Error with a readable message and the HTTP status to answer.</summary>
    public ReleaseFilesException(string message, HttpStatusCode status = HttpStatusCode.BadGateway)
        : base(Texts.Render(message, "en"))
    {
        Packed = message;
        Status = status;
    }

    /// <summary>Message to show (translated when it is a known text).</summary>
    public string Packed { get; }

    /// <summary>HTTP status to answer.</summary>
    public HttpStatusCode Status { get; }
}
