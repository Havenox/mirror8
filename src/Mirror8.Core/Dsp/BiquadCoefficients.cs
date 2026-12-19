namespace Mirror8.Core.Dsp;

/// <summary>
/// Coeficientes normalizados de um filtro biquad Peaking EQ (Robert Bristow-Johnson).
/// </summary>
public readonly record struct BiquadCoefficients(
    float B0,
    float B1,
    float B2,
    float A1,
    float A2,
    bool IsBypass)
{
    public const float BypassGainThresholdDb = 0.01f;

    public static BiquadCoefficients Identity => new(1f, 0f, 0f, 0f, 0f, true);

    public static BiquadCoefficients CreatePeakingEq(
        float sampleRate,
        float frequencyHz,
        float gainDb,
        float qFactor)
    {
        if (sampleRate <= 0f || !float.IsFinite(sampleRate))
        {
            return Identity;
        }

        float safeGain = float.IsFinite(gainDb) ? Math.Clamp(gainDb, -12f, 12f) : 0f;
        if (MathF.Abs(safeGain) < BypassGainThresholdDb)
        {
            return Identity;
        }

        float maxFreq = MathF.Min(20000f, 0.45f * sampleRate);
        float safeFreq = float.IsFinite(frequencyHz) ? Math.Clamp(frequencyHz, 20f, maxFreq) : 1000f;
        float safeQ = float.IsFinite(qFactor) ? Math.Clamp(qFactor, 0.3f, 10f) : 1.0f;

        double a = Math.Pow(10.0, safeGain / 40.0);
        double omega0 = 2.0 * Math.PI * safeFreq / sampleRate;
        double sinW0 = Math.Sin(omega0);
        double cosW0 = Math.Cos(omega0);
        double alpha = sinW0 / (2.0 * safeQ);

        double b0 = 1.0 + (alpha * a);
        double b1 = -2.0 * cosW0;
        double b2 = 1.0 - (alpha * a);
        double a0 = 1.0 + (alpha / a);
        double a1 = -2.0 * cosW0;
        double a2 = 1.0 - (alpha / a);

        double invA0 = 1.0 / a0;
        return new BiquadCoefficients(
            (float)(b0 * invA0),
            (float)(b1 * invA0),
            (float)(b2 * invA0),
            (float)(a1 * invA0),
            (float)(a2 * invA0),
            false);
    }

    /// <summary>
    /// Calcula |H(e^(j*omega))|^2 para plotagem da curva de resposta em frequência.
    /// </summary>
    public double EvaluateMagnitudeSquared(double omega)
    {
        if (IsBypass)
        {
            return 1.0;
        }

        double cos1 = Math.Cos(omega);
        double sin1 = Math.Sin(omega);
        double cos2 = Math.Cos(2.0 * omega);
        double sin2 = Math.Sin(2.0 * omega);

        double numRe = B0 + (B1 * cos1) + (B2 * cos2);
        double numIm = (B1 * sin1) + (B2 * sin2);
        double denRe = 1.0 + (A1 * cos1) + (A2 * cos2);
        double denIm = (A1 * sin1) + (A2 * sin2);

        double numSq = (numRe * numRe) + (numIm * numIm);
        double denSq = (denRe * denRe) + (denIm * denIm);
        if (denSq <= 1e-24)
        {
            return 1.0;
        }

        return numSq / denSq;
    }
}
