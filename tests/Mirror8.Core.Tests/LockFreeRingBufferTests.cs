using Mirror8.Core.Buffering;

namespace Mirror8.Core.Tests;

public sealed class LockFreeRingBufferTests
{
    [Fact]
    public void WriteAndRead_PreservesStereoSamplesAcrossWrapAround()
    {
        LockFreeRingBuffer ring = new(capacitySamples: 16); // 8 frames

        float[] first = [1f, -1f, 2f, -2f, 3f, -3f, 4f, -4f, 5f, -5f, 6f, -6f];
        Assert.Equal(12, ring.Write(first));
        Assert.Equal(6, ring.AvailableFrames);

        float[] out1 = new float[8];
        Assert.Equal(8, ring.Read(out1));
        Assert.Equal([1f, -1f, 2f, -2f, 3f, -3f, 4f, -4f], out1);
        Assert.Equal(2, ring.AvailableFrames);

        // Escreve passando do fim do array (wrap-around)
        float[] second = [7f, -7f, 8f, -8f, 9f, -9f, 10f, -10f];
        Assert.Equal(8, ring.Write(second));
        Assert.Equal(6, ring.AvailableFrames);

        float[] out2 = new float[12];
        Assert.Equal(12, ring.Read(out2));
        Assert.Equal([5f, -5f, 6f, -6f, 7f, -7f, 8f, -8f, 9f, -9f, 10f, -10f], out2);
        Assert.Equal(0, ring.AvailableFrames);
        Assert.Equal(0, ring.OverrunCount);
        Assert.Equal(0, ring.UnderrunCount);
    }

    [Fact]
    public void Read_WhenUnderflow_FillsRemainderWithZerosAndIncrementsCounter()
    {
        LockFreeRingBuffer ring = new(capacitySamples: 16);
        float[] input = [0.25f, -0.25f, 0.5f, -0.5f];
        ring.Write(input);

        float[] output = [9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f];
        int realRead = ring.Read(output);

        Assert.Equal(4, realRead);
        Assert.Equal([0.25f, -0.25f, 0.5f, -0.5f, 0f, 0f, 0f, 0f], output);
        Assert.Equal(1, ring.UnderrunCount);
    }

    [Fact]
    public void Write_WhenOverrun_DropsOldestFramesAndKeepsLatest()
    {
        LockFreeRingBuffer ring = new(capacitySamples: 8); // 4 frames
        ring.Write([1f, 1f, 2f, 2f, 3f, 3f]); // 3 frames
        ring.Write([4f, 4f, 5f, 5f]);         // força drop de 1 frame (frame 1)

        Assert.Equal(1, ring.OverrunCount);
        Assert.Equal(4, ring.AvailableFrames);

        float[] output = new float[8];
        Assert.Equal(8, ring.Read(output));
        Assert.Equal([2f, 2f, 3f, 3f, 4f, 4f, 5f, 5f], output);
    }

    [Fact]
    public void Constructor_RejectsNonPowerOfTwoCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeRingBuffer(12));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeRingBuffer(2));
    }

    [Fact]
    public void Reset_ClearsStateAndAvailableSamples()
    {
        LockFreeRingBuffer ring = new(capacitySamples: 16);
        ring.Write([1f, 2f, 3f, 4f]);
        ring.Reset();

        Assert.Equal(0, ring.AvailableSamples);
        Assert.False(ring.TryReadFrame(out _, out _));
    }
}
