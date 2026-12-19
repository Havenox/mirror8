using Microsoft.Win32;
using Mirror8.Core.Abstractions;
using Mirror8.Core.Models;

namespace Mirror8.Audio;

/// <summary>
/// Orquestrador do motor de áudio Zero-Driver (WASAPI Loopback -&gt; N RenderSinkWorkers isolados).
/// </summary>
public sealed class AudioEngine : IAudioEngine
{
    private readonly Lock _controlLock = new();
    private readonly MasterVolumeMonitor _masterVolume = new();
    private readonly Dictionary<string, RenderSinkWorker> _sinks = new(StringComparer.OrdinalIgnoreCase);

    private DeviceWatcher? _watcher;
    private CaptureWorker? _captureWorker;
    private Mirror8Settings _settings = new();
    private EngineStatusSnapshot _status = EngineStatusSnapshot.Stopped;
    private Timer? _resumeTimer;
    private bool _running;
    private bool _disposed;

    public EngineStatusSnapshot Status => Volatile.Read(ref _status);

    public bool IsPaused
    {
        get
        {
            lock (_controlLock)
            {
                return _settings.MirroringPaused;
            }
        }
    }

    public event EventHandler<EngineStatusSnapshot>? StatusChanged;

    public event EventHandler<IReadOnlyList<AudioDeviceInfo>>? DevicesChanged;

    public event EventHandler<string>? WarningRaised;

    public void Start(Mirror8Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_controlLock)
        {
            _settings = settings.Clone().Normalize();
            if (!_running)
            {
                _running = true;
                _watcher = new DeviceWatcher();
                _watcher.DevicesChanged += OnSystemDevicesChanged;
                _watcher.DefaultRenderDeviceChanged += OnSystemDefaultDeviceChanged;
                _watcher.Start();
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
            }

            ReconcilePipelineLocked();
        }

        PublishDevicesChanged();
    }

    public void Stop()
    {
        lock (_controlLock)
        {
            StopCoreLocked();
        }

        PublishStatus(EngineStatusSnapshot.Stopped);
    }

    public IReadOnlyList<AudioDeviceInfo> GetRenderDevices()
    {
        return DeviceCatalog.GetActiveRenderDevices();
    }

    public void ReloadDevices()
    {
        if (_disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            if (_running)
            {
                ReconcilePipelineLocked();
            }
        }

        PublishDevicesChanged();
    }

    public void ApplySettings(Mirror8Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            _settings = settings.Clone().Normalize();
            if (_running)
            {
                ReconcilePipelineLocked();
            }
        }
    }

    public void UpdateDestinationProfile(string deviceId, DestinationProfile profile)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || profile is null || _disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            DestinationProfile normalized = profile.Clone().Normalize();
            _settings.Destinations[deviceId] = normalized;

            if (!_running)
            {
                return;
            }

            // Se o sink já existe e continua habilitado/não pausado, atualiza parâmetros ao vivo sem reiniciar stream.
            if (!_settings.MirroringPaused &&
                normalized.Enabled &&
                _sinks.TryGetValue(deviceId, out RenderSinkWorker? existingSink))
            {
                existingSink.ApplyProfile(normalized);
                return;
            }

            ReconcilePipelineLocked();
        }
    }

    public void SetPaused(bool paused)
    {
        if (_disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            if (_settings.MirroringPaused == paused)
            {
                return;
            }

            _settings.MirroringPaused = paused;
            if (_running)
            {
                ReconcilePipelineLocked();
            }
        }
    }

    public void DisableAllDestinations()
    {
        if (_disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            foreach (DestinationProfile profile in _settings.Destinations.Values)
            {
                profile.Enabled = false;
            }

            if (_running)
            {
                ReconcilePipelineLocked();
            }
        }
    }

    public bool TrySetDefaultOutputDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        bool ok = PolicyConfigClient.TrySetDefaultEndpoint(deviceId);
        if (!ok)
        {
            WarningRaised?.Invoke(
                this,
                "Não foi possível alterar o dispositivo padrão do Windows neste sistema.");
            return false;
        }

        lock (_controlLock)
        {
            if (!_settings.FollowWindowsDefaultSource)
            {
                _settings.SelectedSourceDeviceId = deviceId;
            }

            if (_running)
            {
                ReconcilePipelineLocked();
            }
        }

        PublishDevicesChanged();
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_controlLock)
        {
            StopCoreLocked();
            _resumeTimer?.Dispose();
            _resumeTimer = null;
            _masterVolume.Dispose();
        }

        PublishStatus(EngineStatusSnapshot.Stopped);
    }

    private void ReconcilePipelineLocked()
    {
        IReadOnlyList<AudioDeviceInfo> devices = DeviceCatalog.GetActiveRenderDevices();
        AudioDeviceInfo? defaultDevice = FindDefaultDevice(devices);
        AudioDeviceInfo? sourceDevice = ResolveSourceDevice(devices, defaultDevice);

        int configuredEnabledCount = CountConfiguredEnabledDestinations(sourceDevice?.Id);

        if (sourceDevice is null)
        {
            StopCaptureAndSinksLocked();
            _masterVolume.Detach();
            PublishStatus(new EngineStatusSnapshot(
                EngineState.Error,
                ActiveSourceId: null,
                ActiveSourceName: "Nenhuma saída ativa",
                ActiveDestinationCount: 0,
                ConfiguredEnabledCount: configuredEnabledCount,
                SampleRate: 48000,
                IsPaused: _settings.MirroringPaused,
                LastError: "Nenhum dispositivo de saída ativo encontrado."));
            return;
        }

        _masterVolume.Attach(sourceDevice.Id);

        if (_settings.MirroringPaused)
        {
            StopCaptureAndSinksLocked();
            PublishStatus(new EngineStatusSnapshot(
                EngineState.Paused,
                sourceDevice.Id,
                sourceDevice.FriendlyName,
                ActiveDestinationCount: 0,
                ConfiguredEnabledCount: configuredEnabledCount,
                SampleRate: 48000,
                IsPaused: true,
                LastError: null));
            return;
        }

        // Coleta destinos ativos que existem e NÃO são a própria fonte (evita auto-espelhamento/feedback).
        Dictionary<string, DestinationProfile> desiredSinks = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < devices.Count; i++)
        {
            AudioDeviceInfo device = devices[i];
            if (string.Equals(device.Id, sourceDevice.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_settings.Destinations.TryGetValue(device.Id, out DestinationProfile? profile) && profile.Enabled)
            {
                desiredSinks[device.Id] = profile;
            }
        }

        // Sem destinos habilitados: para captura e sinks completamente (0.00% CPU).
        if (desiredSinks.Count == 0)
        {
            StopCaptureAndSinksLocked();
            PublishStatus(new EngineStatusSnapshot(
                EngineState.IdleSilence,
                sourceDevice.Id,
                sourceDevice.FriendlyName,
                ActiveDestinationCount: 0,
                ConfiguredEnabledCount: 0,
                SampleRate: 48000,
                IsPaused: false,
                LastError: null));
            return;
        }

        // Garante que o CaptureWorker está apontando para a fonte atual.
        bool sourceChanged = _captureWorker is null ||
                             !string.Equals(_captureWorker.DeviceId, sourceDevice.Id, StringComparison.OrdinalIgnoreCase);

        if (sourceChanged)
        {
            StopCaptureLocked();
            _captureWorker = new CaptureWorker(sourceDevice.Id, OnCaptureStateChanged);
            _captureWorker.Start();
        }

        int targetSampleRate = _captureWorker?.SampleRate ?? 48000;

        // Remove sinks que foram desabilitados, removidos ou viraram a própria fonte.
        List<string> toRemove = [];
        foreach (KeyValuePair<string, RenderSinkWorker> kvp in _sinks)
        {
            if (!desiredSinks.ContainsKey(kvp.Key) || kvp.Value.SampleRate != targetSampleRate)
            {
                toRemove.Add(kvp.Key);
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            string id = toRemove[i];
            if (_sinks.Remove(id, out RenderSinkWorker? removed))
            {
                removed.Dispose();
            }
        }

        // Adiciona novos sinks ou atualiza perfis dos existentes.
        foreach (KeyValuePair<string, DestinationProfile> kvp in desiredSinks)
        {
            if (_sinks.TryGetValue(kvp.Key, out RenderSinkWorker? existing))
            {
                existing.ApplyProfile(kvp.Value);
            }
            else
            {
                RenderSinkWorker worker = new(kvp.Key, targetSampleRate, kvp.Value, _masterVolume);
                _sinks[kvp.Key] = worker;
                worker.Start();
            }
        }

        RenderSinkWorker[] snapshot = [.. _sinks.Values];
        _captureWorker?.UpdateSinksSnapshot(snapshot);

        EngineState state = _status.State == EngineState.Mirroring
            ? EngineState.Mirroring
            : EngineState.IdleSilence;

        PublishStatus(new EngineStatusSnapshot(
            state,
            sourceDevice.Id,
            sourceDevice.FriendlyName,
            ActiveDestinationCount: snapshot.Length,
            ConfiguredEnabledCount: configuredEnabledCount,
            SampleRate: targetSampleRate,
            IsPaused: false,
            LastError: null));
    }

    private void OnCaptureStateChanged(EngineState state, int sampleRate, string? error)
    {
        if (_disposed)
        {
            return;
        }

        // Despacha fora da thread do CaptureWorker para jamais causar deadlock com _controlLock durante Stop/Join.
        _ = ThreadPool.QueueUserWorkItem(_ =>
        {
            EngineStatusSnapshot next;
            lock (_controlLock)
            {
                if (_disposed || !_running || _settings.MirroringPaused)
                {
                    return;
                }

                if (_sinks.Count > 0 && _sinks.Values.First().SampleRate != sampleRate && sampleRate > 0)
                {
                    // Se a taxa da fonte mudou dinamicamente, reconcilia os sinks para o novo sampleRate.
                    ReconcilePipelineLocked();
                    return;
                }

                next = _status with
                {
                    State = state,
                    SampleRate = sampleRate > 0 ? sampleRate : _status.SampleRate,
                    LastError = error,
                    ActiveDestinationCount = _sinks.Count,
                };
            }

            PublishStatus(next);
        });
    }

    private void OnSystemDevicesChanged()
    {
        if (_disposed)
        {
            return;
        }

        // Evita trabalho pesado/locks síncronos dentro da thread de callback COM do Windows.
        _ = ThreadPool.QueueUserWorkItem(static state => ((AudioEngine)state!).ReloadDevices(), this);
    }

    private void OnSystemDefaultDeviceChanged(string? newDefaultId)
    {
        if (_disposed)
        {
            return;
        }

        _ = ThreadPool.QueueUserWorkItem(static state => ((AudioEngine)state!).ReloadDevices(), this);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _disposed)
        {
            return;
        }

        lock (_controlLock)
        {
            if (!_running)
            {
                return;
            }

            _resumeTimer ??= new Timer(static state => ((AudioEngine)state!).ReloadDevices(), this, Timeout.Infinite, Timeout.Infinite);
            _resumeTimer.Change(500, Timeout.Infinite);
        }
    }

    private void StopCoreLocked()
    {
        _running = false;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        if (_watcher is not null)
        {
            _watcher.DevicesChanged -= OnSystemDevicesChanged;
            _watcher.DefaultRenderDeviceChanged -= OnSystemDefaultDeviceChanged;
            _watcher.Dispose();
            _watcher = null;
        }

        StopCaptureAndSinksLocked();
        _masterVolume.Detach();
    }

    private void StopCaptureAndSinksLocked()
    {
        _captureWorker?.UpdateSinksSnapshot([]);
        StopCaptureLocked();

        foreach (RenderSinkWorker sink in _sinks.Values)
        {
            sink.Dispose();
        }

        _sinks.Clear();
    }

    private void StopCaptureLocked()
    {
        if (_captureWorker is not null)
        {
            _captureWorker.Dispose();
            _captureWorker = null;
        }
    }

    private int CountConfiguredEnabledDestinations(string? sourceId)
    {
        int count = 0;
        foreach (KeyValuePair<string, DestinationProfile> kvp in _settings.Destinations)
        {
            if (!kvp.Value.Enabled)
            {
                continue;
            }

            if (sourceId is not null && string.Equals(kvp.Key, sourceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            count++;
        }

        return count;
    }

    private AudioDeviceInfo? ResolveSourceDevice(
        IReadOnlyList<AudioDeviceInfo> devices,
        AudioDeviceInfo? defaultDevice)
    {
        if (!_settings.FollowWindowsDefaultSource && !string.IsNullOrWhiteSpace(_settings.SelectedSourceDeviceId))
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (string.Equals(devices[i].Id, _settings.SelectedSourceDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return devices[i];
                }
            }
        }

        return defaultDevice ?? (devices.Count > 0 ? devices[0] : null);
    }

    private static AudioDeviceInfo? FindDefaultDevice(IReadOnlyList<AudioDeviceInfo> devices)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].IsDefault)
            {
                return devices[i];
            }
        }

        return null;
    }

    private void PublishStatus(EngineStatusSnapshot snapshot)
    {
        Volatile.Write(ref _status, snapshot);
        StatusChanged?.Invoke(this, snapshot);
    }

    private void PublishDevicesChanged()
    {
        DevicesChanged?.Invoke(this, DeviceCatalog.GetActiveRenderDevices());
    }
}
