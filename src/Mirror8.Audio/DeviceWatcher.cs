using System.Runtime.InteropServices;
using Mirror8.Audio.Interop;

namespace Mirror8.Audio;

/// <summary>
/// Observa hot-plug, mudança de estado e troca de dispositivo padrão via IMMNotificationClient.
/// </summary>
internal sealed class DeviceWatcher : IMMNotificationClient, IDisposable
{
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly bool _ownsEnumerator;
    private bool _registered;
    private bool _disposed;

    public DeviceWatcher(IMMDeviceEnumerator? enumerator = null)
    {
        if (enumerator is null)
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _ownsEnumerator = true;
        }
        else
        {
            _enumerator = enumerator;
            _ownsEnumerator = false;
        }
    }

    public event Action? DevicesChanged;

    public event Action<string?>? DefaultRenderDeviceChanged;

    public void Start()
    {
        if (_disposed || _registered)
        {
            return;
        }

        int hr = _enumerator.RegisterEndpointNotificationCallback(this);
        if (hr >= 0)
        {
            _registered = true;
        }
    }

    public void OnDeviceStateChanged(string deviceId, DeviceStateFlags newState)
    {
        DevicesChanged?.Invoke();
    }

    public void OnDeviceAdded(string deviceId)
    {
        DevicesChanged?.Invoke();
    }

    public void OnDeviceRemoved(string deviceId)
    {
        DevicesChanged?.Invoke();
    }

    public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
    {
        if (flow == EDataFlow.Render && role == ERole.Console)
        {
            DefaultRenderDeviceChanged?.Invoke(defaultDeviceId);
            DevicesChanged?.Invoke();
        }
    }

    public void OnPropertyValueChanged(string deviceId, PropertyKey key)
    {
        if (key.FormatId == ComGuids.PkeyDeviceFriendlyName.FormatId &&
            key.PropertyId == ComGuids.PkeyDeviceFriendlyName.PropertyId)
        {
            DevicesChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_registered)
        {
            try
            {
                _ = _enumerator.UnregisterEndpointNotificationCallback(this);
            }
            catch (COMException)
            {
            }

            _registered = false;
        }

        if (_ownsEnumerator)
        {
            DeviceCatalog.ReleaseCom(_enumerator);
        }
    }
}
