using System.Diagnostics;
using Mirror8.Audio.Interop;
using Mirror8.Core.Models;

namespace Mirror8.Audio;

/// <summary>
/// Thread dedicada MMCSS "Pro Audio" (MTA) para captura WASAPI Loopback event-driven com Smart Idle real.
/// Zero alocações dentro do loop de captura.
/// </summary>
internal sealed class CaptureWorker : IDisposable
{
    private const int WaitTimeoutMs = 50;
    private const long IdleSilenceThresholdMs = 150;
    private const long BufferDurationHns = 300_000; // 30 ms
    private const int MaxStagingFrames = 8192;

    private readonly string _deviceId;
    private readonly Action<EngineState, int, string?> _onStateChanged;
    private readonly nint _stopEvent;
    private readonly nint _readyEvent;
    private readonly float[] _stagingBuffer = new float[MaxStagingFrames * 2];

    private RenderSinkWorker[] _sinks = [];
    private Thread? _thread;
    private volatile bool _stopRequested;
    private int _sampleRate = 48000;
    private bool _disposed;

    public CaptureWorker(
        string deviceId,
        Action<EngineState, int, string?> onStateChanged)
    {
        _deviceId = deviceId;
        _onStateChanged = onStateChanged;
        _stopEvent = NativeMethods.CreateEventW(nint.Zero, manualReset: true, initialState: false, name: null);
        _readyEvent = NativeMethods.CreateEventW(nint.Zero, manualReset: false, initialState: false, name: null);
    }

    public string DeviceId => _deviceId;

    public int SampleRate => Volatile.Read(ref _sampleRate);

    public void UpdateSinksSnapshot(RenderSinkWorker[] sinks)
    {
        Volatile.Write(ref _sinks, sinks);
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
            Name = "Mirror8.CaptureWorker",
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

        if (_readyEvent != nint.Zero)
        {
            _ = NativeMethods.CloseHandle(_readyEvent);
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
                bool ranSuccessfully = RunCaptureSession();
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

    private unsafe bool RunCaptureSession()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        nint mixFormatPtr = nint.Zero;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            device = DeviceCatalog.GetDeviceById(enumerator, _deviceId);
            if (device is null)
            {
                _onStateChanged(EngineState.Error, Volatile.Read(ref _sampleRate), "Dispositivo fonte indisponível.");
                return false;
            }

            Guid clientIid = ComGuids.AudioClientIid;
            int hr = device.Activate(in clientIid, ClsCtx.All, nint.Zero, out object? clientObj);
            if (hr < 0 || clientObj is not IAudioClient client)
            {
                _onStateChanged(EngineState.Error, Volatile.Read(ref _sampleRate), "Falha ao ativar captura WASAPI.");
                return false;
            }

            audioClient = client;
            hr = audioClient.GetMixFormat(out mixFormatPtr);
            if (hr < 0 || mixFormatPtr == nint.Zero)
            {
                _onStateChanged(EngineState.Error, Volatile.Read(ref _sampleRate), "Falha ao obter formato de áudio da fonte.");
                return false;
            }

            AudioMixFormatInfo formatInfo = WaveFormatHelper.Inspect(mixFormatPtr);
            int sampleRate = formatInfo.SampleRate > 0 ? formatInfo.SampleRate : 48000;
            Volatile.Write(ref _sampleRate, sampleRate);

            bool eventDriven = true;
            AudioClientStreamFlags flags = AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback;
            hr = audioClient.Initialize(
                AudioClientShareMode.Shared,
                flags,
                BufferDurationHns,
                0,
                mixFormatPtr,
                nint.Zero);

            if (hr < 0)
            {
                // Fallback seguro caso o driver rejeite EventCallback em modo Loopback.
                eventDriven = false;
                hr = audioClient.Initialize(
                    AudioClientShareMode.Shared,
                    AudioClientStreamFlags.Loopback,
                    BufferDurationHns,
                    0,
                    mixFormatPtr,
                    nint.Zero);
            }

            if (hr < 0)
            {
                _onStateChanged(EngineState.Error, sampleRate, "Falha ao inicializar stream Loopback.");
                return false;
            }

            if (eventDriven)
            {
                hr = audioClient.SetEventHandle(_readyEvent);
                if (hr < 0)
                {
                    eventDriven = false;
                }
            }

            Guid captureIid = ComGuids.AudioCaptureClientIid;
            hr = audioClient.GetService(in captureIid, out object? captureObj);
            if (hr < 0 || captureObj is not IAudioCaptureClient cap)
            {
                _onStateChanged(EngineState.Error, sampleRate, "Falha ao obter IAudioCaptureClient.");
                return false;
            }

            captureClient = cap;
            hr = audioClient.Start();
            if (hr < 0)
            {
                _onStateChanged(EngineState.Error, sampleRate, "Falha ao iniciar captura Loopback.");
                return false;
            }

            bool isIdle = true;
            long lastAudibleTick = Stopwatch.GetTimestamp();
            long idleThresholdTicks = (Stopwatch.Frequency * IdleSilenceThresholdMs) / 1000;
            _onStateChanged(EngineState.IdleSilence, sampleRate, null);

            nint* handles = stackalloc nint[2];
            handles[0] = _stopEvent;
            handles[1] = _readyEvent;

            // Hot path zero-alloc: apenas Span, arrays pré-alocados e Volatile.Read.
            while (!_stopRequested)
            {
                uint waitResult;
                if (eventDriven)
                {
                    waitResult = NativeMethods.WaitForMultipleObjects(2, handles, waitAll: false, WaitTimeoutMs);
                    if (waitResult == ComGuids.WaitObject0)
                    {
                        break;
                    }
                }
                else
                {
                    waitResult = NativeMethods.WaitForSingleObject(_stopEvent, 10);
                    if (waitResult == ComGuids.WaitObject0)
                    {
                        break;
                    }
                }

                bool drainedAnyAudible = false;
                bool deviceInvalidated = false;

                while (!_stopRequested)
                {
                    int packetHr = captureClient.GetNextPacketSize(out uint nextPacketFrames);
                    if (packetHr == ComGuids.AudclntEDeviceInvalidated ||
                        packetHr == ComGuids.AudclntEResourcesInvalidated)
                    {
                        deviceInvalidated = true;
                        break;
                    }

                    if (packetHr < 0 || nextPacketFrames == 0)
                    {
                        break;
                    }

                    int bufHr = captureClient.GetBuffer(
                        out nint dataPtr,
                        out uint framesToRead,
                        out uint bufferFlags,
                        out _,
                        out _);

                    if (bufHr == ComGuids.AudclntEBufferEmpty)
                    {
                        break;
                    }

                    if (bufHr == ComGuids.AudclntEDeviceInvalidated ||
                        bufHr == ComGuids.AudclntEResourcesInvalidated)
                    {
                        deviceInvalidated = true;
                        break;
                    }

                    if (bufHr < 0)
                    {
                        break;
                    }

                    try
                    {
                        int frames = (int)Math.Min(framesToRead, MaxStagingFrames);
                        bool isSilentFlag = (bufferFlags & ComGuids.BufferFlagSilent) != 0;

                        if (!isSilentFlag && frames > 0 && dataPtr != nint.Zero)
                        {
                            Span<float> stagingSpan = _stagingBuffer.AsSpan(0, frames * 2);
                            bool converted = WaveFormatHelper.ConvertToStereoFloat32(
                                dataPtr,
                                frames,
                                in formatInfo,
                                stagingSpan,
                                out bool hasAudible);

                            if (converted && hasAudible)
                            {
                                drainedAnyAudible = true;
                                if (isIdle)
                                {
                                    isIdle = false;
                                    _onStateChanged(EngineState.Mirroring, sampleRate, null);
                                    NotifySinksActive();
                                }

                                RenderSinkWorker[] activeSinks = Volatile.Read(ref _sinks);
                                for (int i = 0; i < activeSinks.Length; i++)
                                {
                                    activeSinks[i].EnqueueAudio(stagingSpan, wakeIfIdle: true);
                                }
                            }
                            else if (converted && !isIdle)
                            {
                                // Ainda em janela curta de cauda silenciosa: mantém continuidade até o timeout.
                                RenderSinkWorker[] activeSinks = Volatile.Read(ref _sinks);
                                for (int i = 0; i < activeSinks.Length; i++)
                                {
                                    activeSinks[i].EnqueueAudio(stagingSpan, wakeIfIdle: false);
                                }
                            }
                        }
                    }
                    finally
                    {
                        _ = captureClient.ReleaseBuffer(framesToRead);
                    }
                }

                if (deviceInvalidated)
                {
                    break;
                }

                long now = Stopwatch.GetTimestamp();
                if (drainedAnyAudible)
                {
                    lastAudibleTick = now;
                }
                else if (!isIdle && (now - lastAudibleTick) >= idleThresholdTicks)
                {
                    isIdle = true;
                    _onStateChanged(EngineState.IdleSilence, sampleRate, null);
                    NotifySinksIdle();
                }
            }

            _ = audioClient.Stop();
            return true;
        }
        catch (Exception) when (!_stopRequested)
        {
            _onStateChanged(EngineState.Error, Volatile.Read(ref _sampleRate), "Erro na captura de áudio.");
            return false;
        }
        finally
        {
            if (mixFormatPtr != nint.Zero)
            {
                NativeMethods.CoTaskMemFree(mixFormatPtr);
            }

            DeviceCatalog.ReleaseCom(captureClient);
            DeviceCatalog.ReleaseCom(audioClient);
            DeviceCatalog.ReleaseCom(device);
            DeviceCatalog.ReleaseCom(enumerator);
        }
    }

    private void NotifySinksActive()
    {
        RenderSinkWorker[] activeSinks = Volatile.Read(ref _sinks);
        for (int i = 0; i < activeSinks.Length; i++)
        {
            activeSinks[i].NotifyAudioActive();
        }
    }

    private void NotifySinksIdle()
    {
        RenderSinkWorker[] activeSinks = Volatile.Read(ref _sinks);
        for (int i = 0; i < activeSinks.Length; i++)
        {
            activeSinks[i].NotifyAudioIdle();
        }
    }
}
