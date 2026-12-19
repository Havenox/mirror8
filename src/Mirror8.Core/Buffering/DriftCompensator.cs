namespace Mirror8.Core.Buffering;

/// <summary>
/// Compensador proporcional suave de clock drift entre fonte e destino independentes.
/// Mantém razão exatamente em 1.0 dentro da banda morta (±4 ms) e limita o ajuste a ±0.2%.
/// Zero alocações no hot path.
/// </summary>
public sealed class DriftCompensator
{
    public const int FadeInSamples = 32;
    public const double DefaultTargetMs = 30.0;
    public const double DefaultDeadbandMs = 4.0;
    public const double DefaultKp = 0.0000015;
    public const double DefaultMaxDeviation = 0.002;

    private readonly double _targetFrames;
    private readonly double _deadbandFrames;
    private readonly double _kp;
    private readonly double _minRatio;
    private readonly double _maxRatio;

    private float _prevL;
    private float _prevR;
    private float _currL;
    private float _currR;
    private bool _hasCurr;
    private double _fracPos;
    private bool _inUnderrun;
    private int _fadeInFramesRemaining;

    public DriftCompensator(
        int sampleRate,
        double targetMs = DefaultTargetMs,
        double deadbandMs = DefaultDeadbandMs,
        double kp = DefaultKp,
        double maxDeviation = DefaultMaxDeviation)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate deve ser positivo.");
        }

        _targetFrames = sampleRate * (targetMs / 1000.0);
        _deadbandFrames = sampleRate * (deadbandMs / 1000.0);
        _kp = kp;
        _minRatio = 1.0 - maxDeviation;
        _maxRatio = 1.0 + maxDeviation;
    }

    public double TargetFrames => _targetFrames;

    public double DeadbandFrames => _deadbandFrames;

    public double ComputeRatio(int bufferedFrames)
    {
        double error = bufferedFrames - _targetFrames;
        if (Math.Abs(error) <= _deadbandFrames)
        {
            return 1.0;
        }

        return Math.Clamp(1.0 + (_kp * error), _minRatio, _maxRatio);
    }

    /// <summary>
    /// Lê frames estéreo do ring buffer aplicando micro-resampling linear quando fora da banda morta.
    /// Em underrun, preenche com silêncio e aplica fade-in suave no retorno para evitar cliques.
    /// </summary>
    public void ReadResampled(LockFreeRingBuffer ring, Span<float> outputInterleaved, out double appliedRatio)
    {
        int outSamples = outputInterleaved.Length & ~1;
        int outFrames = outSamples / 2;
        if (outFrames == 0)
        {
            appliedRatio = 1.0;
            return;
        }

        double ratio = ComputeRatio(ring.AvailableFrames);
        appliedRatio = ratio;

        // Caminho rápido dentro da banda morta sem fase residual: cópia direta sem interpolação.
        if (ratio == 1.0 && _fracPos == 0.0 && !_hasCurr)
        {
            int readSamples = ring.Read(outputInterleaved.Slice(0, outSamples));
            if (readSamples < outSamples)
            {
                _inUnderrun = true;
            }
            else if (_inUnderrun)
            {
                _inUnderrun = false;
                _fadeInFramesRemaining = FadeInSamples;
            }

            if (readSamples >= 2)
            {
                _prevL = outputInterleaved[readSamples - 2];
                _prevR = outputInterleaved[readSamples - 1];
            }

            ApplyFadeInIfNeeded(outputInterleaved, outFrames);
            return;
        }

        bool sawUnderrun = false;
        if (!_hasCurr)
        {
            if (ring.TryReadFrame(out float firstL, out float firstR))
            {
                _currL = firstL;
                _currR = firstR;
                _hasCurr = true;
            }
            else
            {
                outputInterleaved.Slice(0, outSamples).Clear();
                _inUnderrun = true;
                return;
            }
        }

        for (int frame = 0; frame < outFrames; frame++)
        {
            float t = (float)_fracPos;
            float outL = _prevL + ((_currL - _prevL) * t);
            float outR = _prevR + ((_currR - _prevR) * t);

            if (!float.IsFinite(outL))
            {
                outL = 0f;
            }

            if (!float.IsFinite(outR))
            {
                outR = 0f;
            }

            if (_fadeInFramesRemaining > 0)
            {
                float gain = 1.0f - ((float)_fadeInFramesRemaining / FadeInSamples);
                outL *= gain;
                outR *= gain;
                _fadeInFramesRemaining--;
            }

            int idx = frame * 2;
            outputInterleaved[idx] = outL;
            outputInterleaved[idx + 1] = outR;

            _fracPos += ratio;
            while (_fracPos >= 1.0)
            {
                _fracPos -= 1.0;
                _prevL = _currL;
                _prevR = _currR;

                if (ring.TryReadFrame(out float nextL, out float nextR))
                {
                    _currL = nextL;
                    _currR = nextR;
                    if (_inUnderrun)
                    {
                        _inUnderrun = false;
                        _fadeInFramesRemaining = FadeInSamples;
                    }
                }
                else
                {
                    _currL = 0f;
                    _currR = 0f;
                    sawUnderrun = true;
                    _fracPos = 0.0;
                    _hasCurr = false;
                    break;
                }
            }

            if (sawUnderrun)
            {
                int filledSamples = (frame + 1) * 2;
                if (filledSamples < outSamples)
                {
                    outputInterleaved.Slice(filledSamples, outSamples - filledSamples).Clear();
                }

                _inUnderrun = true;
                break;
            }
        }
    }

    public void Reset()
    {
        _prevL = 0f;
        _prevR = 0f;
        _currL = 0f;
        _currR = 0f;
        _hasCurr = false;
        _fracPos = 0.0;
        _inUnderrun = false;
        _fadeInFramesRemaining = 0;
    }

    private void ApplyFadeInIfNeeded(Span<float> interleaved, int frames)
    {
        if (_fadeInFramesRemaining <= 0)
        {
            return;
        }

        for (int i = 0; i < frames && _fadeInFramesRemaining > 0; i++)
        {
            float gain = 1.0f - ((float)_fadeInFramesRemaining / FadeInSamples);
            int idx = i * 2;
            interleaved[idx] *= gain;
            interleaved[idx + 1] *= gain;
            _fadeInFramesRemaining--;
        }
    }
}
