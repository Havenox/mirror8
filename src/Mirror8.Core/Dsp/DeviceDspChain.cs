using Mirror8.Core.Models;

namespace Mirror8.Core.Dsp;

/// <summary>
/// Snapshot imutável de parâmetros DSP trocado atomicamente entre UI e thread de áudio.
/// </summary>
public sealed record DspParametersSnapshot(
    bool EqEnabled,
    bool BoostEnabled,
    float BoostLinearGain,
    bool SoftLimiterEnabled,
    BiquadCoefficients[] EqCoefficients)
{
    public static DspParametersSnapshot Bypass { get; } = new(
        EqEnabled: false,
        BoostEnabled: false,
        BoostLinearGain: 1.0f,
        SoftLimiterEnabled: true,
        EqCoefficients: CreateIdentitySet());

    private static BiquadCoefficients[] CreateIdentitySet()
    {
        BiquadCoefficients[] set = new BiquadCoefficients[DestinationProfile.BandCount];
        for (int i = 0; i < set.Length; i++)
        {
            set[i] = BiquadCoefficients.Identity;
        }

        return set;
    }
}

/// <summary>
/// Orquestra o pipeline DSP pós-sinal de um único destino:
/// Bypass puro quando EqEnabled == false &amp;&amp; BoostEnabled == false;
/// Caso ativo: EQ 6 Bandas -&gt; Boost + Soft-Limiter -&gt; effectiveGain suavizado.
/// Zero alocações no hot path.
/// </summary>
public sealed class DeviceDspChain
{
    private const float GainSmoothingCoeff = 0.01f;

    private readonly SixBandEqualizer _equalizer = new();
    private readonly VolumeBooster _booster = new();
    private DspParametersSnapshot _snapshot = DspParametersSnapshot.Bypass;
    private float _currentEffectiveGain = 1.0f;

    public DspParametersSnapshot CurrentSnapshot => Volatile.Read(ref _snapshot);

    public void Configure(int sampleRate, DestinationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        DestinationProfile normalized = profile.Clone().Normalize();
        BiquadCoefficients[] coeffs = SixBandEqualizer.ComputeCoefficients(sampleRate, normalized.EqBands);
        float boostLinear = VolumeBooster.DbToLinear(normalized.BoostDb);

        DspParametersSnapshot next = new(
            normalized.EqEnabled,
            normalized.BoostEnabled,
            boostLinear,
            normalized.SoftLimiterEnabled,
            coeffs);

        Volatile.Write(ref _snapshot, next);
    }

    public void SetEffectiveGainImmediate(float effectiveGain)
    {
        _currentEffectiveGain = SanitizeGain(effectiveGain);
    }

    public void ProcessStereo(Span<float> interleaved, float targetEffectiveGain)
    {
        int count = interleaved.Length & ~1;
        if (count == 0)
        {
            return;
        }

        float safeTargetGain = SanitizeGain(targetEffectiveGain);
        DspParametersSnapshot snap = Volatile.Read(ref _snapshot);

        // Bypass puro: quando EQ e Boost estão desligados, nenhum biquad ou tanh é executado.
        if (!snap.EqEnabled && !snap.BoostEnabled)
        {
            _booster.Reset(1.0f);
            if (MathF.Abs(_currentEffectiveGain - 1.0f) < 1e-6f &&
                MathF.Abs(safeTargetGain - 1.0f) < 1e-6f)
            {
                _currentEffectiveGain = 1.0f;
                return;
            }

            ApplyEffectiveGain(interleaved.Slice(0, count), safeTargetGain);
            return;
        }

        if (snap.EqEnabled)
        {
            _equalizer.ProcessStereo(interleaved.Slice(0, count), snap.EqCoefficients);
        }

        if (snap.BoostEnabled)
        {
            _booster.ProcessStereo(interleaved.Slice(0, count), snap.BoostLinearGain);
            SoftLimiter.ProcessBuffer(interleaved.Slice(0, count), snap.SoftLimiterEnabled);
        }
        else
        {
            _booster.Reset(1.0f);
        }

        ApplyEffectiveGain(interleaved.Slice(0, count), safeTargetGain);
        SanitizeBuffer(interleaved.Slice(0, count));
    }

    public void Reset()
    {
        _equalizer.Reset();
        _booster.Reset(1.0f);
        _currentEffectiveGain = 1.0f;
    }

    private void ApplyEffectiveGain(Span<float> interleaved, float targetGain)
    {
        float current = _currentEffectiveGain;
        if (MathF.Abs(current - targetGain) < 1e-5f)
        {
            _currentEffectiveGain = targetGain;
            if (MathF.Abs(targetGain - 1.0f) < 1e-5f)
            {
                return;
            }

            if (targetGain == 0f)
            {
                interleaved.Clear();
                return;
            }

            for (int i = 0; i < interleaved.Length; i++)
            {
                interleaved[i] *= targetGain;
            }

            return;
        }

        for (int i = 0; i < interleaved.Length; i += 2)
        {
            current += (targetGain - current) * GainSmoothingCoeff;
            interleaved[i] *= current;
            interleaved[i + 1] *= current;
        }

        if (MathF.Abs(current - targetGain) < 1e-5f)
        {
            current = targetGain;
        }

        _currentEffectiveGain = current;
    }

    private static void SanitizeBuffer(Span<float> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            if (!float.IsFinite(buffer[i]))
            {
                buffer[i] = 0f;
            }
        }
    }

    private static float SanitizeGain(float gain)
    {
        if (!float.IsFinite(gain))
        {
            return 0f;
        }

        return Math.Clamp(gain, 0f, 1f);
    }
}
