namespace Mirror8.Core.Models;

/// <summary>
/// Perfil persistido por Device ID do Windows para cada destino espelhado.
/// Boost e Equalizador nascem sempre desligados (bypass puro por padrão).
/// </summary>
public sealed class DestinationProfile
{
    public const int BandCount = 6;
    public const float MinVolume = 0f;
    public const float MaxVolume = 1f;
    public const float MinBoostDb = 0f;
    public const float MaxBoostDb = 18f;

    public static ReadOnlySpan<float> DefaultFrequenciesHz => [60f, 230f, 910f, 3600f, 8000f, 14000f];

    public bool Enabled { get; set; }

    public string FriendlyNameSnapshot { get; set; } = string.Empty;

    public float Volume { get; set; } = 1.0f;

    public bool SyncMasterVolume { get; set; } = true;

    public bool BoostEnabled { get; set; }

    public float BoostDb { get; set; }

    public bool SoftLimiterEnabled { get; set; } = true;

    public bool EqEnabled { get; set; }

    public EqBandConfig[] EqBands { get; set; } = CreateDefaultBands();

    public static EqBandConfig[] CreateDefaultBands()
    {
        ReadOnlySpan<float> freqs = DefaultFrequenciesHz;
        EqBandConfig[] bands = new EqBandConfig[BandCount];
        for (int i = 0; i < BandCount; i++)
        {
            bands[i] = new EqBandConfig
            {
                FrequencyHz = freqs[i],
                GainDb = 0f,
                QFactor = EqBandConfig.DefaultQFactor,
            };
        }

        return bands;
    }

    public static DestinationProfile CreateDefault(string friendlyNameSnapshot = "")
    {
        return new DestinationProfile
        {
            Enabled = false,
            FriendlyNameSnapshot = friendlyNameSnapshot ?? string.Empty,
            Volume = 1.0f,
            SyncMasterVolume = true,
            BoostEnabled = false,
            BoostDb = 0f,
            SoftLimiterEnabled = true,
            EqEnabled = false,
            EqBands = CreateDefaultBands(),
        };
    }

    public DestinationProfile Clone()
    {
        EqBandConfig[] clonedBands = new EqBandConfig[BandCount];
        ReadOnlySpan<float> freqs = DefaultFrequenciesHz;
        for (int i = 0; i < BandCount; i++)
        {
            if (EqBands is not null && i < EqBands.Length && EqBands[i] is not null)
            {
                clonedBands[i] = EqBands[i].Clone();
            }
            else
            {
                clonedBands[i] = new EqBandConfig
                {
                    FrequencyHz = freqs[i],
                    GainDb = 0f,
                    QFactor = EqBandConfig.DefaultQFactor,
                };
            }
        }

        return new DestinationProfile
        {
            Enabled = Enabled,
            FriendlyNameSnapshot = FriendlyNameSnapshot ?? string.Empty,
            Volume = Volume,
            SyncMasterVolume = SyncMasterVolume,
            BoostEnabled = BoostEnabled,
            BoostDb = BoostDb,
            SoftLimiterEnabled = SoftLimiterEnabled,
            EqEnabled = EqEnabled,
            EqBands = clonedBands,
        };
    }

    public DestinationProfile Normalize()
    {
        FriendlyNameSnapshot ??= string.Empty;

        Volume = float.IsFinite(Volume)
            ? Math.Clamp(Volume, MinVolume, MaxVolume)
            : 1.0f;

        BoostDb = float.IsFinite(BoostDb)
            ? Math.Clamp(BoostDb, MinBoostDb, MaxBoostDb)
            : 0f;

        ReadOnlySpan<float> defaultFreqs = DefaultFrequenciesHz;
        EqBandConfig[] normalized = new EqBandConfig[BandCount];
        for (int i = 0; i < BandCount; i++)
        {
            EqBandConfig? existing = EqBands is not null && i < EqBands.Length ? EqBands[i] : null;
            if (existing is null)
            {
                normalized[i] = new EqBandConfig
                {
                    FrequencyHz = defaultFreqs[i],
                    GainDb = 0f,
                    QFactor = EqBandConfig.DefaultQFactor,
                };
            }
            else
            {
                normalized[i] = existing.Normalize(defaultFreqs[i]);
            }
        }

        EqBands = normalized;
        return this;
    }
}
