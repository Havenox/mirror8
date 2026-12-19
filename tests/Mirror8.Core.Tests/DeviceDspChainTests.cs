using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.Core.Tests;

public sealed class DeviceDspChainTests
{
    [Fact]
    public void ProcessStereo_WhenBothDisabledAndUnityGain_IsBitIdenticalBypass()
    {
        DestinationProfile profile = DestinationProfile.CreateDefault("P2");
        Assert.False(profile.EqEnabled);
        Assert.False(profile.BoostEnabled);

        DeviceDspChain chain = new();
        chain.Configure(48000, profile);

        float[] original = [0.123456f, -0.654321f, 0.999999f, -1.0f, 0.0f, 0.0001f];
        float[] buffer = [.. original];

        chain.ProcessStereo(buffer, targetEffectiveGain: 1.0f);

        for (int i = 0; i < original.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(original[i]), BitConverter.SingleToInt32Bits(buffer[i]));
        }
    }

    [Fact]
    public void ProcessStereo_WhenBoostActiveWithLimiter_LimitsBeforeEffectiveGain()
    {
        DestinationProfile profile = DestinationProfile.CreateDefault("P2");
        profile.BoostEnabled = true;
        profile.BoostDb = 18.0f;
        profile.SoftLimiterEnabled = true;

        DeviceDspChain chain = new();
        chain.Configure(48000, profile);
        chain.SetEffectiveGainImmediate(0.5f);

        float[] buffer = new float[2048];
        Array.Fill(buffer, 0.5f); // após +18 dB -> ~3.97 -> limiter ~0.988 -> * 0.5 -> ~0.494

        chain.ProcessStereo(buffer, targetEffectiveGain: 0.5f);

        // Após suavização do booster convergir, saída deve ficar abaixo de 0.5 * Ceiling.
        Assert.InRange(buffer[^1], 0.48f, 0.5f * SoftLimiter.Ceiling + 0.001f);
    }

    [Fact]
    public void ProcessStereo_WhenBypassWithEffectiveGain_ScalesSmoothly()
    {
        DestinationProfile profile = DestinationProfile.CreateDefault("P2");
        DeviceDspChain chain = new();
        chain.Configure(48000, profile);
        chain.SetEffectiveGainImmediate(0.25f);

        float[] buffer = [0.8f, -0.8f, 0.4f, -0.4f];
        chain.ProcessStereo(buffer, targetEffectiveGain: 0.25f);

        Assert.Equal([0.2f, -0.2f, 0.1f, -0.1f], buffer);
    }
}
