namespace Mirror8.Core.Models;

/// <summary>
/// Configuração raiz persistida em %AppData%\Mirror8\settings.json.
/// </summary>
public sealed class Mirror8Settings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public bool StartWithWindows { get; set; }

    public bool FollowWindowsDefaultSource { get; set; } = true;

    public string? SelectedSourceDeviceId { get; set; }

    public bool MirroringPaused { get; set; }

    public Dictionary<string, DestinationProfile> Destinations { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Mirror8Settings Clone()
    {
        Dictionary<string, DestinationProfile> clonedDestinations = new(StringComparer.OrdinalIgnoreCase);
        if (Destinations is not null)
        {
            foreach (KeyValuePair<string, DestinationProfile> entry in Destinations)
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null)
                {
                    continue;
                }

                clonedDestinations[entry.Key] = entry.Value.Clone();
            }
        }

        return new Mirror8Settings
        {
            SchemaVersion = SchemaVersion,
            StartWithWindows = StartWithWindows,
            FollowWindowsDefaultSource = FollowWindowsDefaultSource,
            SelectedSourceDeviceId = SelectedSourceDeviceId,
            MirroringPaused = MirroringPaused,
            Destinations = clonedDestinations,
        };
    }

    public Mirror8Settings Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        SelectedSourceDeviceId = string.IsNullOrWhiteSpace(SelectedSourceDeviceId)
            ? null
            : SelectedSourceDeviceId.Trim();

        Dictionary<string, DestinationProfile> normalized = new(StringComparer.OrdinalIgnoreCase);
        if (Destinations is not null)
        {
            foreach (KeyValuePair<string, DestinationProfile> entry in Destinations)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    continue;
                }

                string key = entry.Key.Trim();
                DestinationProfile profile = entry.Value ?? DestinationProfile.CreateDefault();
                normalized[key] = profile.Normalize();
            }
        }

        Destinations = normalized;
        return this;
    }
}
