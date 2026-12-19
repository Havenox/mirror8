using Mirror8.Core.Dsp;

namespace Mirror8.Core.Tests;

public sealed class VolumeBoostAndLimiterTests
{
    [Theory]
    [InlineData(0f, 1.0f)]
    [InlineData(6.0206f, 2.0f)]
    [InlineData(12.0412f, 4.0f)]
    [InlineData(18f, 7.943282f)]
    [InlineData(50f, 7.943282f)] // clamp em +18 dB
    [InlineData(-5f, 1.0f)]      // clamp em 0 dB
    public void VolumeBooster_DbToLinear_MatchesExpectedRatio(float boostDb, float expectedLinear)
    {
        Assert.Equal(expectedLinear, VolumeBooster.DbToLinear(boostDb), precision: 4);
    }

    [Theory]
    [InlineData(0.0f)]
    [InlineData(0.5f)]
    [InlineData(-0.5f)]
    [InlineData(SoftLimiter.Threshold)]
    [InlineData(-SoftLimiter.Threshold)]
    public void SoftLimiter_BelowThreshold_IsStrictlyLinear(float input)
    {
        Assert.Equal(input, SoftLimiter.ProcessSample(input, softLimiterEnabled: true));
    }

    [Theory]
    [InlineData(1.2f)]
    [InlineData(5.0f)]
    [InlineData(50.0f)]
    [InlineData(-10.0f)]
    public void SoftLimiter_AboveThreshold_StaysWithinCeiling(float input)
    {
        float output = SoftLimiter.ProcessSample(input, softLimiterEnabled: true);
        Assert.True(MathF.Abs(output) <= SoftLimiter.Ceiling);
        Assert.Equal(MathF.Sign(input), MathF.Sign(output));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void SoftLimiter_NonFiniteInput_ReturnsZero(float input)
    {
        Assert.Equal(0f, SoftLimiter.ProcessSample(input, softLimiterEnabled: true));
        Assert.Equal(0f, SoftLimiter.ProcessSample(input, softLimiterEnabled: false));
    }

    [Fact]
    public void SoftLimiter_Disabled_HardClampsAtUnity()
    {
        Assert.Equal(1.0f, SoftLimiter.ProcessSample(3.0f, softLimiterEnabled: false));
        Assert.Equal(-1.0f, SoftLimiter.ProcessSample(-3.0f, softLimiterEnabled: false));
    }
}
