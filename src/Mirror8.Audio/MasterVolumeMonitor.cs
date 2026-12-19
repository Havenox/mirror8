using System.Runtime.InteropServices;
using Mirror8.Audio.Interop;

namespace Mirror8.Audio;

/// <summary>
/// Monitor 100% somente leitura do volume e mute mestre do endpoint fonte.
/// Nunca escreve de volta no endpoint para eliminar qualquer risco de loop de feedback.
/// </summary>
public sealed class MasterVolumeMonitor : IAudioEndpointVolumeCallback, IDisposable
{
    private readonly Lock _lock = new();
    private IAudioEndpointVolume? _endpointVolume;
    private string? _attachedDeviceId;
    private float _scalar = 1.0f;
    private int _isMuted;
    private bool _disposed;

    public float Scalar => Volatile.Read(ref _scalar);

    public bool IsMuted => Volatile.Read(ref _isMuted) != 0;

    public string? AttachedDeviceId
    {
        get
        {
            lock (_lock)
            {
                return _attachedDeviceId;
            }
        }
    }

    public event Action<float, bool>? MasterVolumeChanged;

    public void Attach(string? deviceId)
    {
        if (_disposed)
        {
            return;
        }

        lock (_lock)
        {
            if (string.Equals(_attachedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DetachCore();

            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return;
            }

            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                device = DeviceCatalog.GetDeviceById(enumerator, deviceId);
                if (device is null)
                {
                    return;
                }

                Guid iid = ComGuids.AudioEndpointVolumeIid;
                int hr = device.Activate(in iid, ClsCtx.All, nint.Zero, out object? obj);
                if (hr < 0 || obj is not IAudioEndpointVolume volume)
                {
                    return;
                }

                _endpointVolume = volume;
                _attachedDeviceId = deviceId;

                if (volume.GetMasterVolumeLevelScalar(out float level) >= 0 && float.IsFinite(level))
                {
                    Volatile.Write(ref _scalar, Math.Clamp(level, 0f, 1f));
                }

                if (volume.GetMute(out bool muted) >= 0)
                {
                    Volatile.Write(ref _isMuted, muted ? 1 : 0);
                }

                _ = volume.RegisterControlChangeNotify(this);
            }
            catch (COMException)
            {
                DetachCore();
            }
            finally
            {
                DeviceCatalog.ReleaseCom(device);
                DeviceCatalog.ReleaseCom(enumerator);
            }
        }

        MasterVolumeChanged?.Invoke(Scalar, IsMuted);
    }

    public void Detach()
    {
        lock (_lock)
        {
            DetachCore();
        }
    }

    public unsafe int OnNotify(nint notifyData)
    {
        if (notifyData == nint.Zero)
        {
            return ComGuids.SOk;
        }

        AudioVolumeNotificationData* data = (AudioVolumeNotificationData*)notifyData;
        float rawVolume = data->MasterVolume;
        float scalar = float.IsFinite(rawVolume) ? Math.Clamp(rawVolume, 0f, 1f) : 1.0f;
        bool muted = data->Muted != 0;

        Volatile.Write(ref _scalar, scalar);
        Volatile.Write(ref _isMuted, muted ? 1 : 0);
        MasterVolumeChanged?.Invoke(scalar, muted);

        return ComGuids.SOk;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    private void DetachCore()
    {
        if (_endpointVolume is not null)
        {
            try
            {
                _ = _endpointVolume.UnregisterControlChangeNotify(this);
            }
            catch (COMException)
            {
            }

            DeviceCatalog.ReleaseCom(_endpointVolume);
            _endpointVolume = null;
        }

        _attachedDeviceId = null;
    }
}
