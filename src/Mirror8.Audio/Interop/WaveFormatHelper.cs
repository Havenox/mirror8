using System.Runtime.InteropServices;

namespace Mirror8.Audio.Interop;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormatEx
{
    public ushort FormatTag;
    public ushort Channels;
    public uint SamplesPerSec;
    public uint AvgBytesPerSec;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort ExtraSize;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormatExtensible
{
    public WaveFormatEx Format;
    public ushort ValidBitsPerSample;
    public uint ChannelMask;
    public Guid SubFormat;
}

internal readonly record struct AudioMixFormatInfo(
    int SampleRate,
    int Channels,
    int BitsPerSample,
    bool IsFloat,
    bool IsPcm)
{
    public bool IsStereoFloat32 => IsFloat && Channels == 2 && BitsPerSample == 32;
}

internal static class WaveFormatHelper
{
    public const ushort WaveFormatPcm = 1;
    public const ushort WaveFormatIeeeFloat = 3;
    public const ushort WaveFormatExtensibleTag = 0xFFFE;
    private const uint SpeakerFrontLeft = 0x1;
    private const uint SpeakerFrontRight = 0x2;

    public static WaveFormatExtensible CreateFloat32Stereo(int sampleRate)
    {
        const ushort channels = 2;
        const ushort bitsPerSample = 32;
        ushort blockAlign = channels * (bitsPerSample / 8);

        return new WaveFormatExtensible
        {
            Format = new WaveFormatEx
            {
                FormatTag = WaveFormatExtensibleTag,
                Channels = channels,
                SamplesPerSec = (uint)sampleRate,
                AvgBytesPerSec = (uint)(sampleRate * blockAlign),
                BlockAlign = blockAlign,
                BitsPerSample = bitsPerSample,
                ExtraSize = 22,
            },
            ValidBitsPerSample = bitsPerSample,
            ChannelMask = SpeakerFrontLeft | SpeakerFrontRight,
            SubFormat = ComGuids.KsDataFormatSubtypeIeeeFloat,
        };
    }

    public static unsafe AudioMixFormatInfo Inspect(nint formatPtr)
    {
        if (formatPtr == nint.Zero)
        {
            return new AudioMixFormatInfo(48000, 2, 32, IsFloat: true, IsPcm: false);
        }

        WaveFormatEx* wf = (WaveFormatEx*)formatPtr;
        bool isFloat = wf->FormatTag == WaveFormatIeeeFloat;
        bool isPcm = wf->FormatTag == WaveFormatPcm;

        if (wf->FormatTag == WaveFormatExtensibleTag && wf->ExtraSize >= 22)
        {
            WaveFormatExtensible* ext = (WaveFormatExtensible*)formatPtr;
            isFloat = ext->SubFormat == ComGuids.KsDataFormatSubtypeIeeeFloat;
            isPcm = ext->SubFormat == ComGuids.KsDataFormatSubtypePcm;
        }

        return new AudioMixFormatInfo(
            SampleRate: (int)wf->SamplesPerSec,
            Channels: wf->Channels,
            BitsPerSample: wf->BitsPerSample,
            IsFloat: isFloat,
            IsPcm: isPcm);
    }

    /// <summary>
    /// Converte/faz downmix zero-alloc do formato nativo WASAPI para float32 estéreo interleaved.
    /// Retorna true se algum sample exceder o limiar de silêncio.
    /// </summary>
    public static unsafe bool ConvertToStereoFloat32(
        nint sourcePtr,
        int frames,
        in AudioMixFormatInfo format,
        Span<float> destStereo,
        out bool hasAudibleSignal)
    {
        hasAudibleSignal = false;
        int channels = format.Channels;
        if (frames <= 0 || channels <= 0 || sourcePtr == nint.Zero)
        {
            return false;
        }

        int outSamples = frames * 2;
        if (outSamples > destStereo.Length)
        {
            frames = destStereo.Length / 2;
        }

        const float silenceThreshold = 1e-6f;
        float maxAbs = 0f;

        if (format.IsFloat && format.BitsPerSample == 32)
        {
            float* src = (float*)sourcePtr;
            if (channels == 2)
            {
                ReadOnlySpan<float> srcSpan = new(src, frames * 2);
                srcSpan.CopyTo(destStereo.Slice(0, frames * 2));
                for (int i = 0; i < frames * 2; i++)
                {
                    float a = MathF.Abs(srcSpan[i]);
                    if (a > maxAbs)
                    {
                        maxAbs = a;
                    }
                }
            }
            else if (channels == 1)
            {
                for (int f = 0; f < frames; f++)
                {
                    float s = src[f];
                    destStereo[f * 2] = s;
                    destStereo[(f * 2) + 1] = s;
                    float a = MathF.Abs(s);
                    if (a > maxAbs)
                    {
                        maxAbs = a;
                    }
                }
            }
            else
            {
                // Downmix seguro para streams multicanal (FL/FR + centro/surround atenuados)
                float invExtra = channels > 2 ? 0.5f / (channels - 2) : 0f;
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    float extra = 0f;
                    for (int c = 2; c < channels; c++)
                    {
                        extra += src[baseIdx + c];
                    }

                    float l = src[baseIdx] + (extra * invExtra);
                    float r = src[baseIdx + 1] + (extra * invExtra);
                    destStereo[f * 2] = l;
                    destStereo[(f * 2) + 1] = r;

                    float aL = MathF.Abs(l);
                    float aR = MathF.Abs(r);
                    if (aL > maxAbs)
                    {
                        maxAbs = aL;
                    }

                    if (aR > maxAbs)
                    {
                        maxAbs = aR;
                    }
                }
            }

            hasAudibleSignal = maxAbs > silenceThreshold;
            return true;
        }

        if (format.IsPcm && format.BitsPerSample == 16)
        {
            short* src = (short*)sourcePtr;
            const float scale = 1.0f / 32768.0f;
            for (int f = 0; f < frames; f++)
            {
                int baseIdx = f * channels;
                float l = src[baseIdx] * scale;
                float r = channels > 1 ? src[baseIdx + 1] * scale : l;
                destStereo[f * 2] = l;
                destStereo[(f * 2) + 1] = r;
                float a = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                if (a > maxAbs)
                {
                    maxAbs = a;
                }
            }

            hasAudibleSignal = maxAbs > silenceThreshold;
            return true;
        }

        if (format.IsPcm && format.BitsPerSample == 32)
        {
            int* src = (int*)sourcePtr;
            const float scale = 1.0f / 2147483648.0f;
            for (int f = 0; f < frames; f++)
            {
                int baseIdx = f * channels;
                float l = src[baseIdx] * scale;
                float r = channels > 1 ? src[baseIdx + 1] * scale : l;
                destStereo[f * 2] = l;
                destStereo[(f * 2) + 1] = r;
                float a = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                if (a > maxAbs)
                {
                    maxAbs = a;
                }
            }

            hasAudibleSignal = maxAbs > silenceThreshold;
            return true;
        }

        destStereo.Slice(0, frames * 2).Clear();
        return false;
    }
}
