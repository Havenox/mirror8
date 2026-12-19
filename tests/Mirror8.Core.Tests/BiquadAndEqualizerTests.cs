using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.Core.Tests;

public sealed class BiquadAndEqualizerTests
{
    [Fact]
    public void PeakingEq_ZeroGain_ReturnsBypassIdentity()
    {
        BiquadCoefficients c = BiquadCoefficients.CreatePeakingEq(48000f, 1000f, 0.0f, 1.0f);
        Assert.True(c.IsBypass);
        Assert.Equal(1.0, c.EvaluateMagnitudeSquared(2.0 * Math.PI * 1000.0 / 48000.0), precision: 10);
    }

    [Theory]
    [InlineData(60f, 6.0f)]
    [InlineData(1000f, -6.0f)]
    [InlineData(8000f, 9.0f)]
    public void PeakingEq_AtCenterFrequency_MatchesRequestedGainDb(float freqHz, float gainDb)
    {
        const float sampleRate = 48000f;
        BiquadCoefficients c = BiquadCoefficients.CreatePeakingEq(sampleRate, freqHz, gainDb, 1.0f);
        double omega = 2.0 * Math.PI * freqHz / sampleRate;
        double measuredDb = 10.0 * Math.Log10(c.EvaluateMagnitudeSquared(omega));

        Assert.Equal(gainDb, measuredDb, precision: 2);
    }

    [Fact]
    public void SixBandEqualizer_FlatBands_EvaluatesZeroDbAcrossSpectrum()
    {
        EqBandConfig[] bands = DestinationProfile.CreateDefaultBands();
        double[] freqs = [20, 60, 230, 910, 3600, 8000, 14000, 20000];

        foreach (double f in freqs)
        {
            Assert.Equal(0.0, SixBandEqualizer.EvaluateTotalDb(48000, bands, f), precision: 6);
        }
    }

    [Fact]
    public void SixBandEqualizer_BoostAt1kHz_Amplifies1kHzSineWave()
    {
        const int sampleRate = 48000;
        EqBandConfig[] bands = DestinationProfile.CreateDefaultBands();
        bands[2].FrequencyHz = 1000f;
        bands[2].GainDb = 6.0f;

        SixBandEqualizer eq = new();
        eq.UpdateParameters(sampleRate, bands);

        const int frames = 4800; // 100 ms para estabilizar resposta
        float[] buffer = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            float s = 0.25f * MathF.Sin(2f * MathF.PI * 1000f * i / sampleRate);
            buffer[i * 2] = s;
            buffer[(i * 2) + 1] = s;
        }

        float inputRms = ComputeRms(buffer, startFrame: 2400);
        eq.ProcessStereo(buffer);
        float outputRms = ComputeRms(buffer, startFrame: 2400);

        float gainDb = 20f * MathF.Log10(outputRms / inputRms);
        Assert.InRange(gainDb, 5.5f, 6.5f);
    }

    [Fact]
    public void EqPresets_ApplyExpectedBandGainsAndResetRestoresDefaults()
    {
        EqBandConfig[] bands = DestinationProfile.CreateDefaultBands();
        EqPresets.ApplyPreset(bands, EqPresetKind.Bass);
        Assert.Equal(5.0f, bands[0].GainDb);
        Assert.Equal(3.5f, bands[1].GainDb);

        EqPresets.ApplyPreset(bands, EqPresetKind.Vocal);
        Assert.Equal(4.0f, bands[3].GainDb);

        EqBandConfig[] reset = EqPresets.ResetToFlat();
        Assert.All(reset, b => Assert.Equal(0f, b.GainDb));
        Assert.Equal(60f, reset[0].FrequencyHz);
        Assert.Equal(14000f, reset[5].FrequencyHz);
    }

    [Theory]
    [InlineData("230", 230f)]
    [InlineData("230 Hz", 230f)]
    [InlineData("3.5k", 3500f)]
    [InlineData("3,5 kHz", 3500f)]
    [InlineData("5", 20f)]
    [InlineData("50k", 20000f)]
    public void FrequencyParser_TryParseHz_ParsesAndClampsCorrectly(string input, float expected)
    {
        Assert.True(FrequencyParser.TryParseHz(input, out float parsed));
        Assert.Equal(expected, parsed, precision: 2);
    }

    [Fact]
    public void FrequencyParser_FormatShort_MatchesExpectedLabels()
    {
        Assert.Equal("60", FrequencyParser.FormatShort(60f));
        Assert.Equal("230", FrequencyParser.FormatShort(230f));
        Assert.Equal("3.6k", FrequencyParser.FormatShort(3600f));
        Assert.Equal("8k", FrequencyParser.FormatShort(8000f));
        Assert.Equal("14k", FrequencyParser.FormatShort(14000f));
    }

    private static float ComputeRms(float[] interleaved, int startFrame)
    {
        double sumSq = 0.0;
        int startSample = startFrame * 2;
        int count = interleaved.Length - startSample;
        for (int i = startSample; i < interleaved.Length; i++)
        {
            sumSq += interleaved[i] * interleaved[i];
        }

        return (float)Math.Sqrt(sumSq / count);
    }
}
