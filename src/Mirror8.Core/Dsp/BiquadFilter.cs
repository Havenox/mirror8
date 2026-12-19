namespace Mirror8.Core.Dsp;

/// <summary>
/// Filtro biquad estéreo em Direct Form II Transposed (estável em float32, zero-alloc).
/// </summary>
public sealed class BiquadFilter
{
    private float _z1L;
    private float _z2L;
    private float _z1R;
    private float _z2R;

    public void ProcessStereo(Span<float> interleaved, in BiquadCoefficients c)
    {
        if (c.IsBypass)
        {
            return;
        }

        float b0 = c.B0;
        float b1 = c.B1;
        float b2 = c.B2;
        float a1 = c.A1;
        float a2 = c.A2;

        float z1L = _z1L;
        float z2L = _z2L;
        float z1R = _z1R;
        float z2R = _z2R;

        int count = interleaved.Length & ~1;
        for (int i = 0; i < count; i += 2)
        {
            float xL = interleaved[i];
            if (!float.IsFinite(xL))
            {
                xL = 0f;
                z1L = 0f;
                z2L = 0f;
            }

            float yL = (b0 * xL) + z1L;
            z1L = (b1 * xL) - (a1 * yL) + z2L;
            z2L = (b2 * xL) - (a2 * yL);
            if (!float.IsFinite(yL) || !float.IsFinite(z1L) || !float.IsFinite(z2L))
            {
                yL = 0f;
                z1L = 0f;
                z2L = 0f;
            }

            float xR = interleaved[i + 1];
            if (!float.IsFinite(xR))
            {
                xR = 0f;
                z1R = 0f;
                z2R = 0f;
            }

            float yR = (b0 * xR) + z1R;
            z1R = (b1 * xR) - (a1 * yR) + z2R;
            z2R = (b2 * xR) - (a2 * yR);
            if (!float.IsFinite(yR) || !float.IsFinite(z1R) || !float.IsFinite(z2R))
            {
                yR = 0f;
                z1R = 0f;
                z2R = 0f;
            }

            interleaved[i] = yL;
            interleaved[i + 1] = yR;
        }

        _z1L = z1L;
        _z2L = z2L;
        _z1R = z1R;
        _z2R = z2R;
    }

    public void Reset()
    {
        _z1L = 0f;
        _z2L = 0f;
        _z1R = 0f;
        _z2R = 0f;
    }
}
