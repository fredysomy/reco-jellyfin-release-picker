namespace Jellyfin.Plugin.RecoPlus.Configuration;

/// <summary>Settings of the Radarr and Sonarr release picker (API keys are secrets, stored apart).</summary>
public sealed partial class PluginConfiguration
{
    /// <summary>Address the Jellyfin server uses to reach Radarr.</summary>
    public string RadarrUrl { get; set; } = "http://radarr:7878";

    /// <summary>Address the Jellyfin server uses to reach Sonarr.</summary>
    public string SonarrUrl { get; set; } = "http://sonarr:8989";
}
