using Mirror8.Core.Models;

namespace Mirror8.Core.Dsp;

/// <summary>
/// Equalizador paramétrico de 6 bandas com bypass por banda e troca atômica de coeficientes.
/// </summary>
public sealed class SixBandEqualizer
{
    private readonly BiquadFilter[] _filters;
    private BiquadCoefficients[] _coefficients;

    public SixBandEqualizer()
    {
        _filters = new BiquadFilter[DestinationProfile.BandCount];
        _coefficients = new BiquadCoefficients[DestinationProfile.BandCount];
        for (int i = 0; i < DestinationProfile.BandCount; i++)
        {
            _filters[i] = new BiquadFilter();
            _coefficients[i] = BiquadCoefficients.Identity;
        }
    }

    public static BiquadCoefficients[] ComputeCoefficients(int sampleRate, ReadOnlySpan<EqBandConfig> bands)
    {
        BiquadCoefficients[] next = new BiquadCoefficients[DestinationProfile.BandCount];
        int count = Math.Min(DestinationProfile.BandCount, bands.Length);
        for (int i = 0; i < DestinationProfile.BandCount; i++)
        {
            if (i < count && bands[i] is not null)
            {
                EqBandConfig band = bands[i];
                next[i] = BiquadCoefficients.CreatePeakingEq(
                    sampleRate,
                    band.FrequencyHz,
                    band.GainDb,
                    band.QFactor);
            }
            else
            {
                next[i] = BiquadCoefficients.Identity;
            }
        }

        return next;
    }

    public void UpdateParameters(int sampleRate, ReadOnlySpan<EqBandConfig> bands)
    {
        BiquadCoefficients[] next = ComputeCoefficients(sampleRate, bands);
        Volatile.Write(ref _coefficients, next);
    }

    public void SetCoefficientsSnapshot(BiquadCoefficients[] coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Volatile.Write(ref _coefficients, coefficients);
    }

    public void ProcessStereo(Span<float> interleaved)
    {
        BiquadCoefficients[] coeffs = Volatile.Read(ref _coefficients);
        ProcessStereo(interleaved, coeffs);
    }

    public void ProcessStereo(Span<float> interleaved, BiquadCoefficients[] coeffs)
    {
        int count = Math.Min(_filters.Length, coeffs.Length);
        for (int i = 0; i < count; i++)
        {
            if (!coeffs[i].IsBypass)
            {
                _filters[i].ProcessStereo(interleaved, in coeffs[i]);
            }
        }
    }

    public static double EvaluateTotalDb(int sampleRate, ReadOnlySpan<EqBandConfig> bands, double frequencyHz)
    {
        if (sampleRate <= 0 || frequencyHz <= 0.0)
        {
            return 0.0;
        }

        double omega = 2.0 * Math.PI * frequencyHz / sampleRate;
        double totalDb = 0.0;
        int count = Math.Min(DestinationProfile.BandCount, bands.Length);

        for (int i = 0; i < count; i++)
        {
            EqBandConfig? band = bands[i];
            if (band is null)
            {
                continue;
            }

            BiquadCoefficients c = BiquadCoefficients.CreatePeakingEq(
                sampleRate,
                band.FrequencyHz,
                band.GainDb,
                band.QFactor);

            if (c.IsBypass)
            {
                continue;
            }

            double magSq = c.EvaluateMagnitudeSquared(omega);
            totalDb += 10.0 * Math.Log10(Math.Max(magSq, 1e-12));
        }

        return totalDb;
    }

    public void Reset()
    {
        for (int i = 0; i < _filters.Length; i++)
        {
            _filters[i].Reset();
        }
    }
}
