using Mirror8.Core.Models;

namespace Mirror8.Core.Dsp;

/// <summary>
/// Ganho linear em dB (0 a +18 dB) com suavização por amostra para evitar cliques.
/// </summary>
public sealed class VolumeBooster
{
    private const float SmoothingCoeff = 0.005f;
    private float _currentGain = 1.0f;

    public static float DbToLinear(float boostDb)
    {
        if (!float.IsFinite(boostDb))
        {
            return 1.0f;
        }

        float clamped = Math.Clamp(boostDb, DestinationProfile.MinBoostDb, DestinationProfile.MaxBoostDb);
        if (clamped <= 0.0001f)
        {
            return 1.0f;
        }

        return MathF.Pow(10f, clamped / 20f);
    }

    public void ProcessStereo(Span<float> interleaved, float targetGain)
    {
        if (!float.IsFinite(targetGain) || targetGain < 0f)
        {
            targetGain = 1.0f;
        }

        float current = _currentGain;
        int count = interleaved.Length & ~1;

        if (MathF.Abs(current - targetGain) < 1e-5f)
        {
            _currentGain = targetGain;
            if (MathF.Abs(targetGain - 1.0f) < 1e-5f)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                interleaved[i] *= targetGain;
            }

            return;
        }

        for (int i = 0; i < count; i += 2)
        {
            current += (targetGain - current) * SmoothingCoeff;
            interleaved[i] *= current;
            interleaved[i + 1] *= current;
        }

        if (MathF.Abs(current - targetGain) < 1e-5f)
        {
            current = targetGain;
        }

        _currentGain = current;
    }

    public void Reset(float initialGain = 1.0f)
    {
        _currentGain = float.IsFinite(initialGain) && initialGain >= 0f ? initialGain : 1.0f;
    }
}
