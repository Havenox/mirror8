using System.Numerics;

namespace Mirror8.Core.Buffering;

/// <summary>
/// Ring buffer SPSC (single-producer, single-consumer) lock-free para áudio estéreo float32 interleaved.
/// Zero alocações no hot path; capacidade sempre potência de 2 e múltiplo de 2 (alinhada a frames).
/// </summary>
public sealed class LockFreeRingBuffer
{
    public const int DefaultCapacitySamples = 16384; // 8192 frames estéreo (~170 ms @ 48 kHz)
    private const int StereoChannels = 2;

    private readonly float[] _buffer;
    private readonly int _mask;
    private long _writeIndex;
    private long _readIndex;
    private long _overrunCount;
    private long _underrunCount;

    public LockFreeRingBuffer(int capacitySamples = DefaultCapacitySamples)
    {
        if (capacitySamples < 4 || !BitOperations.IsPow2(capacitySamples))
        {
            throw new ArgumentOutOfRangeException(
                nameof(capacitySamples),
                "A capacidade do ring buffer deve ser uma potência de 2 >= 4.");
        }

        _buffer = new float[capacitySamples];
        _mask = capacitySamples - 1;
    }

    public int CapacitySamples => _buffer.Length;

    public int CapacityFrames => _buffer.Length / StereoChannels;

    public int AvailableSamples
    {
        get
        {
            long write = Volatile.Read(ref _writeIndex);
            long read = Volatile.Read(ref _readIndex);
            long diff = write - read;
            if (diff <= 0)
            {
                return 0;
            }

            return diff >= _buffer.Length ? _buffer.Length : (int)diff;
        }
    }

    public int AvailableFrames => AvailableSamples / StereoChannels;

    public long OverrunCount => Volatile.Read(ref _overrunCount);

    public long UnderrunCount => Volatile.Read(ref _underrunCount);

    /// <summary>
    /// Escreve samples estéreo interleaved sem bloquear o produtor.
    /// Em caso de overrun, descarta os frames mais antigos para manter a latência limitada.
    /// </summary>
    public int Write(ReadOnlySpan<float> interleavedStereo)
    {
        int samplesToWrite = interleavedStereo.Length & ~1;
        if (samplesToWrite == 0)
        {
            return 0;
        }

        // Se o bloco exceder a capacidade total, mantém apenas o sufixo mais recente.
        if (samplesToWrite > _buffer.Length)
        {
            int skip = samplesToWrite - _buffer.Length;
            interleavedStereo = interleavedStereo.Slice(skip, _buffer.Length);
            samplesToWrite = _buffer.Length;
            Interlocked.Increment(ref _overrunCount);
        }

        long write = Volatile.Read(ref _writeIndex);
        long read = Volatile.Read(ref _readIndex);
        long free = _buffer.Length - (write - read);

        if (free < samplesToWrite)
        {
            long drop = (samplesToWrite - free + 1) & ~1L;
            Volatile.Write(ref _readIndex, read + drop);
            Interlocked.Increment(ref _overrunCount);
        }

        int writePos = (int)(write & _mask);
        int firstPart = Math.Min(samplesToWrite, _buffer.Length - writePos);
        interleavedStereo.Slice(0, firstPart).CopyTo(_buffer.AsSpan(writePos, firstPart));

        int remaining = samplesToWrite - firstPart;
        if (remaining > 0)
        {
            interleavedStereo.Slice(firstPart, remaining).CopyTo(_buffer.AsSpan(0, remaining));
        }

        Volatile.Write(ref _writeIndex, write + samplesToWrite);
        return samplesToWrite;
    }

    /// <summary>
    /// Lê samples estéreo interleaved. Se não houver dados suficientes, preenche o restante com zeros.
    /// Retorna a quantidade de samples reais lidos do buffer.
    /// </summary>
    public int Read(Span<float> destination)
    {
        int requested = destination.Length & ~1;
        if (requested == 0)
        {
            return 0;
        }

        long write = Volatile.Read(ref _writeIndex);
        long read = Volatile.Read(ref _readIndex);
        long available = write - read;
        if (available < 0)
        {
            available = 0;
        }

        if (available > _buffer.Length)
        {
            // Proteção defensiva caso o produtor tenha avançado readIndex concorrentemente.
            read = write - _buffer.Length;
            available = _buffer.Length;
        }

        int toRead = (int)Math.Min(available, requested) & ~1;
        if (toRead > 0)
        {
            int readPos = (int)(read & _mask);
            int firstPart = Math.Min(toRead, _buffer.Length - readPos);
            _buffer.AsSpan(readPos, firstPart).CopyTo(destination.Slice(0, firstPart));

            int remaining = toRead - firstPart;
            if (remaining > 0)
            {
                _buffer.AsSpan(0, remaining).CopyTo(destination.Slice(firstPart, remaining));
            }

            Volatile.Write(ref _readIndex, read + toRead);
        }

        if (toRead < requested)
        {
            destination.Slice(toRead, requested - toRead).Clear();
            Interlocked.Increment(ref _underrunCount);
        }

        return toRead;
    }

    /// <summary>
    /// Tenta ler exatamente um frame estéreo (L, R) sem contabilizar underrun nem limpar saída.
    /// </summary>
    public bool TryReadFrame(out float left, out float right)
    {
        long write = Volatile.Read(ref _writeIndex);
        long read = Volatile.Read(ref _readIndex);
        long available = write - read;
        if (available < StereoChannels)
        {
            left = 0f;
            right = 0f;
            return false;
        }

        if (available > _buffer.Length)
        {
            read = write - _buffer.Length;
        }

        int readPos = (int)(read & _mask);
        left = _buffer[readPos];
        right = _buffer[(readPos + 1) & _mask];
        Volatile.Write(ref _readIndex, read + StereoChannels);
        return true;
    }

    public void Reset()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        Volatile.Write(ref _readIndex, 0);
        Volatile.Write(ref _writeIndex, 0);
    }
}
