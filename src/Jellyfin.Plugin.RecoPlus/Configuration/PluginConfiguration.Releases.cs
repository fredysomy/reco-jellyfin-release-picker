namespace Jellyfin.Plugin.RecoPlus.Configuration;

/// <summary>Settings of the Radarr and Sonarr release picker (API keys are secrets, stored apart).</summary>
public sealed partial class PluginConfiguration
{
    /// <summary>Address the Jellyfin server uses to reach Radarr.</summary>
    public string RadarrUrl { get; set; } = "http://radarr:7878";

    /// <summary>Address the Jellyfin server uses to reach Sonarr.</summary>
    public string SonarrUrl { get; set; } = "http://sonarr:8989";

    /// <summary>Address the Jellyfin server uses to reach Prowlarr (download URLs from a Prowlarr host are rewritten to it).</summary>
    public string ProwlarrUrl { get; set; } = "http://prowlarr:9696";

    /// <summary>Address the Jellyfin server uses to reach the torrent metadata helper.</summary>
    public string TorrentMetaUrl { get; set; } = "http://release-picker:8080";
}
