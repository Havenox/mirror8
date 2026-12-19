using Mirror8.Core.Buffering;

namespace Mirror8.Core.Tests;

public sealed class DriftCompensatorTests
{
    [Fact]
    public void ComputeRatio_InsideDeadband_ReturnsExactOne()
    {
        DriftCompensator compensator = new(sampleRate: 48000); // target 1440 frames, deadband ±192

        Assert.Equal(1.0, compensator.ComputeRatio(1440));
        Assert.Equal(1.0, compensator.ComputeRatio(1440 + 192));
        Assert.Equal(1.0, compensator.ComputeRatio(1440 - 192));
    }

    [Fact]
    public void ComputeRatio_OutsideDeadband_ClampsWithinSpecBounds()
    {
        DriftCompensator compensator = new(sampleRate: 48000);

        double high = compensator.ComputeRatio(10000);
        double low = compensator.ComputeRatio(0);
        double slightHigh = compensator.ComputeRatio(2000);
        double slightLow = compensator.ComputeRatio(900);

        Assert.Equal(1.002, high, precision: 6);
        Assert.Equal(0.998, low, precision: 6);
        Assert.InRange(slightHigh, 1.0, 1.002);
        Assert.InRange(slightLow, 0.998, 1.0);
    }

    [Fact]
    public void ReadResampled_WhenResamplingActive_ProducesFiniteContinuousSignal()
    {
        const int sampleRate = 48000;
        LockFreeRingBuffer ring = new(capacitySamples: 16384);
        DriftCompensator compensator = new(sampleRate);

        // Preenche acima do target (força ratio > 1.0)
        float[] input = new float[8000];
        for (int frame = 0; frame < 4000; frame++)
        {
            float sample = MathF.Sin(2f * MathF.PI * 440f * frame / sampleRate);
            input[frame * 2] = sample;
            input[(frame * 2) + 1] = -sample;
        }

        ring.Write(input);

        float[] output = new float[960]; // 10 ms @ 48 kHz
        compensator.ReadResampled(ring, output, out double ratio);

        Assert.True(ratio > 1.0);
        Assert.All(output, sample => Assert.True(float.IsFinite(sample)));
        // Verifica continuidade estéreo anti-simétrica
        for (int frame = 0; frame < 480; frame++)
        {
            Assert.Equal(output[frame * 2], -output[(frame * 2) + 1], precision: 5);
        }
    }

    [Fact]
    public void ReadResampled_AfterUnderrun_AppliesFadeInAndRecovers()
    {
        LockFreeRingBuffer ring = new(capacitySamples: 1024);
        DriftCompensator compensator = new(sampleRate: 48000);

        // Primeiro lê com buffer vazio para acionar estado de underrun
        float[] silence = new float[64];
        compensator.ReadResampled(ring, silence, out _);
        Assert.All(silence, s => Assert.Equal(0f, s));

        // Agora fornece sinal DC constante = 1.0f e verifica rampa de fade-in
        float[] dc = new float[512];
        Array.Fill(dc, 1.0f);
        ring.Write(dc);

        float[] output = new float[128];
        compensator.ReadResampled(ring, output, out _);

        Assert.True(output[0] < 0.2f);
        Assert.Equal(1.0f, output[^1], precision: 4);
    }
}
