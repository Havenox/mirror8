namespace Mirror8.Core.Dsp;

/// <summary>
/// Limitador suave com joelho tanh (-1.5 dBFS até -0.1 dBFS) e proteção anti-NaN/Infinity.
/// </summary>
public static class SoftLimiter
{
    public const float Threshold = 0.841395f; // -1.5 dBFS
    public const float Ceiling = 0.988553f;   // -0.1 dBFS
    public const float KneeWidth = Ceiling - Threshold;

    public static float ProcessSample(float x, bool softLimiterEnabled)
    {
        if (!float.IsFinite(x))
        {
            return 0f;
        }

        if (!softLimiterEnabled)
        {
            return Math.Clamp(x, -1.0f, 1.0f);
        }

        float abs = MathF.Abs(x);
        if (abs <= Threshold)
        {
            return x;
        }

        float excess = (abs - Threshold) / KneeWidth;
        float limited = Threshold + (KneeWidth * MathF.Tanh(excess));
        return MathF.CopySign(limited, x);
    }

    public static void ProcessBuffer(Span<float> buffer, bool softLimiterEnabled)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = ProcessSample(buffer[i], softLimiterEnabled);
        }
    }
}
