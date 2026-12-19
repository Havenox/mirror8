namespace Mirror8.Core.Models;

/// <summary>
/// Configuração de uma banda paramétrica (Peaking EQ) do equalizador de 6 bandas.
/// </summary>
public sealed class EqBandConfig
{
    public const float MinFrequencyHz = 20f;
    public const float MaxFrequencyHz = 20000f;
    public const float MinGainDb = -12f;
    public const float MaxGainDb = 12f;
    public const float MinQFactor = 0.3f;
    public const float MaxQFactor = 10f;
    public const float DefaultQFactor = 1.0f;

    public float FrequencyHz { get; set; } = 1000f;

    public float GainDb { get; set; }

    public float QFactor { get; set; } = DefaultQFactor;

    public EqBandConfig Clone()
    {
        return new EqBandConfig
        {
            FrequencyHz = FrequencyHz,
            GainDb = GainDb,
            QFactor = QFactor,
        };
    }

    public EqBandConfig Normalize(float fallbackFrequencyHz = 1000f)
    {
        FrequencyHz = float.IsFinite(FrequencyHz)
            ? Math.Clamp(FrequencyHz, MinFrequencyHz, MaxFrequencyHz)
            : Math.Clamp(fallbackFrequencyHz, MinFrequencyHz, MaxFrequencyHz);

        GainDb = float.IsFinite(GainDb)
            ? Math.Clamp(GainDb, MinGainDb, MaxGainDb)
            : 0f;

        QFactor = float.IsFinite(QFactor)
            ? Math.Clamp(QFactor, MinQFactor, MaxQFactor)
            : DefaultQFactor;

        return this;
    }
}
