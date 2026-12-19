using System.Runtime.InteropServices;
using Mirror8.Audio.Interop;
using Mirror8.Core.Buffering;
using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.Audio;

/// <summary>
/// Thread dedicada MMCSS "Pro Audio" (MTA) por destino espelhado.
/// Isola falhas de endpoint, compensa clock drift e aplica DSP pós-sinal com zero alocações no hot path.
/// </summary>
internal sealed class RenderSinkWorker : IDisposable
{
    private const long BufferDurationHns = 300_000; // 30 ms
    private const int MaxWorkFrames = 8192;

    private readonly string _deviceId;
    private readonly int _sampleRate;
    private readonly MasterVolumeMonitor _masterVolume;
    private readonly LockFreeRingBuffer _ringBuffer = new(LockFreeRingBuffer.DefaultCapacitySamples);
    private readonly DriftCompensator _driftCompensator;
    private readonly DeviceDspChain _dspChain = new();
    private readonly float[] _workBuffer = new float[MaxWorkFrames * 2];

    private readonly nint _stopEvent;
    private readonly nint _wakeEvent;
    private readonly nint _renderReadyEvent;

    private float _destinationVolume = 1.0f;
    private int _syncMasterVolume = 1;
    private int _isIdle = 1;
    private volatile bool _stopRequested;
    private Thread? _thread;
    private bool _disposed;

    public RenderSinkWorker(
        string deviceId,
        int sampleRate,
        DestinationProfile initialProfile,
        MasterVolumeMonitor masterVolume)
    {
        _deviceId = deviceId;
        _sampleRate = sampleRate > 0 ? sampleRate : 48000;
        _masterVolume = masterVolume;
        _driftCompensator = new DriftCompensator(_sampleRate);

        _stopEvent = NativeMethods.CreateEventW(nint.Zero, manualReset: true, initialState: false, name: null);
        _wakeEvent = NativeMethods.CreateEventW(nint.Zero, manualReset: false, initialState: false, name: null);
        _renderReadyEvent = NativeMethods.CreateEventW(nint.Zero, manualReset: false, initialState: false, name: null);

        ApplyProfile(initialProfile);
        _dspChain.SetEffectiveGainImmediate(ComputeEffectiveGain());
    }

    public string DeviceId => _deviceId;

    public int SampleRate => _sampleRate;

    public void ApplyProfile(DestinationProfile profile)
    {
        DestinationProfile normalized = profile.Clone().Normalize();
        Volatile.Write(ref _destinationVolume, normalized.Volume);
        Volatile.Write(ref _syncMasterVolume, normalized.SyncMasterVolume ? 1 : 0);
        _dspChain.Configure(_sampleRate, normalized);
    }

    public void EnqueueAudio(ReadOnlySpan<float> interleavedStereo, bool wakeIfIdle = false)
    {
        _ = _ringBuffer.Write(interleavedStereo);
        if (wakeIfIdle && Volatile.Read(ref _isIdle) != 0)
        {
            NotifyAudioActive();
        }
    }

    public void NotifyAudioActive()
    {
        if (Interlocked.Exchange(ref _isIdle, 0) != 0)
        {
            _ = NativeMethods.SetEvent(_wakeEvent);
        }
    }

    public void NotifyAudioIdle()
    {
        Volatile.Write(ref _isIdle, 1);
    }

    public void Start()
    {
        if (_disposed || _thread is not null)
        {
            return;
        }

        _stopRequested = false;
        _ = NativeMethods.ResetEvent(_stopEvent);

        Thread thread = new(ThreadEntry)
        {
            Name = "Mirror8.RenderSink",
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.MTA);
        _thread = thread;
        thread.Start();
    }

    public void Stop()
    {
        _stopRequested = true;
        if (_stopEvent != nint.Zero)
        {
            _ = NativeMethods.SetEvent(_stopEvent);
        }

        Thread? thread = _thread;
        if (thread is not null)
        {
            thread.Join(1500);
            _thread = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();

        if (_renderReadyEvent != nint.Zero)
        {
            _ = NativeMethods.CloseHandle(_renderReadyEvent);
        }

        if (_wakeEvent != nint.Zero)
        {
            _ = NativeMethods.CloseHandle(_wakeEvent);
        }

        if (_stopEvent != nint.Zero)
        {
            _ = NativeMethods.CloseHandle(_stopEvent);
        }
    }

    private void ThreadEntry()
    {
        nint avrtHandle = NativeMethods.AvSetMmThreadCharacteristicsW("Pro Audio", out _);
        int backoffMs = 250;

        try
        {
            while (!_stopRequested)
            {
                bool ranSuccessfully = RunRenderSession();
                if (_stopRequested)
                {
                    break;
                }

                backoffMs = ranSuccessfully ? 250 : Math.Min(backoffMs * 2, 5000);
                uint wait = NativeMethods.WaitForSingleObject(_stopEvent, (uint)backoffMs);
                if (wait == ComGuids.WaitObject0)
                {
                    break;
                }
            }
        }
        finally
        {
            if (avrtHandle != nint.Zero)
            {
                _ = NativeMethods.AvRevertMmThreadCharacteristics(avrtHandle);
            }
        }
    }

    private unsafe bool RunRenderSession()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioRenderClient? renderClient = null;
        nint formatPtr = nint.Zero;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            device = DeviceCatalog.GetDeviceById(enumerator, _deviceId);
            if (device is null)
            {
                return false;
            }

            Guid clientIid = ComGuids.AudioClientIid;
            int hr = device.Activate(in clientIid, ClsCtx.All, nint.Zero, out object? clientObj);
            if (hr < 0 || clientObj is not IAudioClient client)
            {
                return false;
            }

            audioClient = client;
            WaveFormatExtensible format = WaveFormatHelper.CreateFloat32Stereo(_sampleRate);
            int formatSize = Marshal.SizeOf<WaveFormatExtensible>();
            formatPtr = Marshal.AllocCoTaskMem(formatSize);
            Marshal.StructureToPtr(format, formatPtr, fDeleteOld: false);

            AudioClientStreamFlags flags =
                AudioClientStreamFlags.EventCallback |
                AudioClientStreamFlags.AutoConvertPcm |
                AudioClientStreamFlags.SrcDefaultQuality;

            hr = audioClient.Initialize(
                AudioClientShareMode.Shared,
                flags,
                BufferDurationHns,
                0,
                formatPtr,
                nint.Zero);

            if (hr < 0)
            {
                return false;
            }

            hr = audioClient.SetEventHandle(_renderReadyEvent);
            if (hr < 0)
            {
                return false;
            }

            hr = audioClient.GetBufferSize(out uint bufferFrameCount);
            if (hr < 0 || bufferFrameCount == 0)
            {
                return false;
            }

            Guid renderIid = ComGuids.AudioRenderClientIid;
            hr = audioClient.GetService(in renderIid, out object? renderObj);
            if (hr < 0 || renderObj is not IAudioRenderClient renderer)
            {
                return false;
            }

            renderClient = renderer;

            nint* idleHandles = stackalloc nint[2];
            idleHandles[0] = _stopEvent;
            idleHandles[1] = _wakeEvent;

            nint* activeHandles = stackalloc nint[2];
            activeHandles[0] = _stopEvent;
            activeHandles[1] = _renderReadyEvent;

            bool isStreaming = false;

            // Hot path zero-alloc: dorme com ~0% CPU quando em silêncio e acorda instantaneamente no áudio.
            while (!_stopRequested)
            {
                if (Volatile.Read(ref _isIdle) != 0)
                {
                    if (isStreaming)
                    {
                        _ = audioClient.Stop();
                        _ = audioClient.Reset();
                        isStreaming = false;
                        _ringBuffer.Reset();
                        _driftCompensator.Reset();
                        _dspChain.Reset();
                        _dspChain.SetEffectiveGainImmediate(ComputeEffectiveGain());
                    }

                    uint idleWait = NativeMethods.WaitForMultipleObjects(2, idleHandles, waitAll: false, ComGuids.Infinite);
                    if (idleWait == ComGuids.WaitObject0)
                    {
                        break;
                    }

                    if (idleWait != ComGuids.WaitObject0 + 1)
                    {
                        continue;
                    }

                    // Pré-carrega até 10 ms de silêncio antes de Start() para garantir disparo imediato de EventCallback.
                    PrimeRenderBuffer(audioClient, renderClient, bufferFrameCount);

                    int startHr = audioClient.Start();
                    if (startHr == ComGuids.AudclntEDeviceInvalidated ||
                        startHr == ComGuids.AudclntEResourcesInvalidated ||
                        startHr < 0)
                    {
                        return false;
                    }

                    isStreaming = true;
                }
                else if (!isStreaming)
                {
                    PrimeRenderBuffer(audioClient, renderClient, bufferFrameCount);

                    int startHr = audioClient.Start();
                    if (startHr == ComGuids.AudclntEDeviceInvalidated ||
                        startHr == ComGuids.AudclntEResourcesInvalidated ||
                        startHr < 0)
                    {
                        return false;
                    }

                    isStreaming = true;
                }

                uint waitResult = NativeMethods.WaitForMultipleObjects(2, activeHandles, waitAll: false, 50);
                if (waitResult == ComGuids.WaitObject0)
                {
                    break;
                }

                if (waitResult == ComGuids.WaitTimeout)
                {
                    continue;
                }

                int padHr = audioClient.GetCurrentPadding(out uint paddingFrames);
                if (padHr == ComGuids.AudclntEDeviceInvalidated ||
                    padHr == ComGuids.AudclntEResourcesInvalidated)
                {
                    return false;
                }

                if (padHr < 0)
                {
                    continue;
                }

                uint availableFrames = bufferFrameCount > paddingFrames ? bufferFrameCount - paddingFrames : 0;
                if (availableFrames == 0)
                {
                    continue;
                }

                uint framesToWrite = Math.Min(availableFrames, MaxWorkFrames);
                int getHr = renderClient.GetBuffer(framesToWrite, out nint outPtr);
                if (getHr == ComGuids.AudclntEDeviceInvalidated ||
                    getHr == ComGuids.AudclntEResourcesInvalidated)
                {
                    return false;
                }

                if (getHr < 0 || outPtr == nint.Zero)
                {
                    continue;
                }

                int samplesToWrite = (int)framesToWrite * 2;
                Span<float> workSpan = _workBuffer.AsSpan(0, samplesToWrite);

                _driftCompensator.ReadResampled(_ringBuffer, workSpan, out _);
                float effectiveGain = ComputeEffectiveGain();
                _dspChain.ProcessStereo(workSpan, effectiveGain);

                Span<float> deviceSpan = new((float*)outPtr, samplesToWrite);
                workSpan.CopyTo(deviceSpan);

                int relHr = renderClient.ReleaseBuffer(framesToWrite, 0);
                if (relHr == ComGuids.AudclntEDeviceInvalidated ||
                    relHr == ComGuids.AudclntEResourcesInvalidated)
                {
                    return false;
                }
            }

            if (isStreaming)
            {
                _ = audioClient.Stop();
            }

            return true;
        }
        catch (Exception) when (!_stopRequested)
        {
            return false;
        }
        finally
        {
            if (formatPtr != nint.Zero)
            {
                Marshal.FreeCoTaskMem(formatPtr);
            }

            DeviceCatalog.ReleaseCom(renderClient);
            DeviceCatalog.ReleaseCom(audioClient);
            DeviceCatalog.ReleaseCom(device);
            DeviceCatalog.ReleaseCom(enumerator);
        }
    }

    private void PrimeRenderBuffer(
        IAudioClient audioClient,
        IAudioRenderClient renderClient,
        uint bufferFrameCount)
    {
        if (audioClient.GetCurrentPadding(out uint paddingFrames) < 0 || paddingFrames > 0)
        {
            return;
        }

        uint primeFrames = Math.Min(bufferFrameCount, (uint)Math.Max(1, _sampleRate / 100));
        if (renderClient.GetBuffer(primeFrames, out _) >= 0)
        {
            _ = renderClient.ReleaseBuffer(primeFrames, ComGuids.BufferFlagSilent);
        }
    }

    private float ComputeEffectiveGain()
    {
        float destVolume = Volatile.Read(ref _destinationVolume);
        bool syncMaster = Volatile.Read(ref _syncMasterVolume) != 0;
        if (!syncMaster)
        {
            return destVolume;
        }

        return _masterVolume.IsMuted ? 0f : _masterVolume.Scalar * destVolume;
    }
}
