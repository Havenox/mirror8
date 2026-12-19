using Mirror8.Core.Models;

namespace Mirror8.Core.Dsp;

public enum EqPresetKind
{
    Flat,
    Bass,
    Vocal,
    Agudos,
}

/// <summary>
/// Presets rápidos do equalizador de 6 bandas conforme especificação DSP.
/// </summary>
public static class EqPresets
{
    public static ReadOnlySpan<float> GetGainsDb(EqPresetKind preset) => preset switch
    {
        EqPresetKind.Flat => [0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f],
        EqPresetKind.Bass => [5.0f, 3.5f, 0.0f, 0.0f, 1.0f, 1.0f],
        EqPresetKind.Vocal => [-1.5f, -1.0f, 2.5f, 4.0f, 2.0f, 0.0f],
        EqPresetKind.Agudos => [0.0f, 0.0f, 0.0f, 2.0f, 3.5f, 4.5f],
        _ => [0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f],
    };

    public static void ApplyPreset(EqBandConfig[] bands, EqPresetKind preset)
    {
        ArgumentNullException.ThrowIfNull(bands);
        ReadOnlySpan<float> gains = GetGainsDb(preset);
        int count = Math.Min(bands.Length, gains.Length);
        for (int i = 0; i < count; i++)
        {
            if (bands[i] is not null)
            {
                bands[i].GainDb = gains[i];
            }
        }
    }

    public static EqBandConfig[] ResetToFlat()
    {
        return DestinationProfile.CreateDefaultBands();
    }
}
