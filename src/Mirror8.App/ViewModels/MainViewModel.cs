using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mirror8.App.Services;
using Mirror8.Core.Abstractions;
using Mirror8.Core.Models;
using Mirror8.Core.Persistence;

namespace Mirror8.App.ViewModels;

internal sealed class MainViewModel : ObservableObject
{
    private readonly IAudioEngine _engine;
    private readonly SettingsStore _settingsStore;
    private readonly Mirror8Settings _settings;
    private readonly Dispatcher _dispatcher;
    private readonly Action _requestExit;

    private AudioDeviceInfo? _selectedSource;
    private DeviceDspViewModel? _selectedDspViewModel;
    private bool _isSettingsOpen;
    private bool _suppressSourceSelection;
    private EngineStatusSnapshot _status = EngineStatusSnapshot.Stopped;
    private string? _warningMessage;

    public MainViewModel(
        IAudioEngine engine,
        SettingsStore settingsStore,
        Mirror8Settings settings,
        Dispatcher dispatcher,
        Action requestExit)
    {
        _engine = engine;
        _settingsStore = settingsStore;
        _settings = settings;
        _dispatcher = dispatcher;
        _requestExit = requestExit;

        AvailableSources = [];
        Destinations = [];

        // Sincroniza flag inicial com o registro real (sem gravar nada!).
        _settings.StartWithWindows = AutostartService.IsEnabled();

        TogglePauseCommand = new RelayCommand(() => IsMirroringPaused = !IsMirroringPaused);
        ToggleSettingsCommand = new RelayCommand(() => IsSettingsOpen = !IsSettingsOpen);
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        ReloadDevicesCommand = new RelayCommand(() => _engine.ReloadDevices());
        DisableAllDestinationsCommand = new RelayCommand(DisableAllDestinations);
        DismissWarningCommand = new RelayCommand(() => WarningMessage = null);
        ExitCommand = new RelayCommand(_requestExit);

        _engine.DevicesChanged += OnEngineDevicesChanged;
        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.WarningRaised += OnEngineWarningRaised;

        RebuildDeviceLists(_engine.GetRenderDevices());
        ApplyStatusSnapshot(_engine.Status);
    }

    public ObservableCollection<AudioDeviceInfo> AvailableSources { get; }

    public ObservableCollection<DestinationItemViewModel> Destinations { get; }

    public AudioDeviceInfo? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (SetProperty(ref _selectedSource, value) && !_suppressSourceSelection && value is not null)
            {
                OnUserSelectedSource(value);
            }
        }
    }

    public DeviceDspViewModel? SelectedDspViewModel
    {
        get => _selectedDspViewModel;
        private set
        {
            if (SetProperty(ref _selectedDspViewModel, value))
            {
                OnPropertyChanged(nameof(IsDspViewOpen));
            }
        }
    }

    public bool IsDspViewOpen => _selectedDspViewModel is not null;

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetProperty(ref _isSettingsOpen, value);
    }

    public bool IsMirroringPaused
    {
        get => _settings.MirroringPaused;
        set
        {
            if (_settings.MirroringPaused == value)
            {
                return;
            }

            _settings.MirroringPaused = value;
            _engine.SetPaused(value);
            _settingsStore.ScheduleSave(_settings);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PauseButtonGlyph));
            OnPropertyChanged(nameof(PauseButtonTooltip));
        }
    }

    public string PauseButtonGlyph => _settings.MirroringPaused ? "▶" : "⏸";

    public string PauseButtonTooltip => _settings.MirroringPaused
        ? "Retomar espelhamento (mantém os destinos marcados)"
        : "Pausar espelhamento sem perder os destinos marcados";

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (_settings.StartWithWindows == value)
            {
                return;
            }

            bool ok = AutostartService.SetEnabled(value);
            if (!ok)
            {
                WarningMessage = "Não foi possível atualizar a inicialização com o Windows.";
                OnPropertyChanged();
                return;
            }

            _settings.StartWithWindows = value;
            _settingsStore.ScheduleSave(_settings);
            OnPropertyChanged();
        }
    }

    public bool FollowWindowsDefaultSource
    {
        get => _settings.FollowWindowsDefaultSource;
        set
        {
            if (_settings.FollowWindowsDefaultSource == value)
            {
                return;
            }

            _settings.FollowWindowsDefaultSource = value;
            if (value)
            {
                _settings.SelectedSourceDeviceId = null;
            }
            else if (_selectedSource is not null)
            {
                _settings.SelectedSourceDeviceId = _selectedSource.Id;
            }

            _engine.ApplySettings(_settings);
            _settingsStore.ScheduleSave(_settings);
            OnPropertyChanged();
        }
    }

    public bool HasNoDestinations => Destinations.Count == 0;

    public string ActiveDestinationsLabel
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Destinations.Count; i++)
            {
                if (Destinations[i].Enabled)
                {
                    count++;
                }
            }

            return count == 1
                ? "ESPELHAR PARA (1 ativo)"
                : string.Create(CultureInfo.InvariantCulture, $"ESPELHAR PARA ({count} ativos)");
        }
    }

    public string StatusBadgeText => _status.State switch
    {
        EngineState.Mirroring => string.Create(CultureInfo.InvariantCulture, $"Espelhando · {_status.ActiveDestinationCount}"),
        EngineState.Paused => "Pausado",
        EngineState.Error => "Atenção",
        _ => "Em espera",
    };

    public Brush StatusDotBrush => _status.State switch
    {
        EngineState.Mirroring => CreateFrozenBrush(0xFF, 0x64, 0xDC, 0xB8),
        EngineState.Paused => CreateFrozenBrush(0xFF, 0xFB, 0xBF, 0x24),
        EngineState.Error => CreateFrozenBrush(0xFF, 0xEF, 0x44, 0x44),
        _ => CreateFrozenBrush(0xFF, 0x7A, 0x7A, 0x7A),
    };

    public string FooterStatusText
    {
        get
        {
            int kHz = Math.Max(1, _status.SampleRate / 1000);
            return _status.State switch
            {
                EngineState.Mirroring => string.Create(CultureInfo.InvariantCulture, $"Loopback ativo · {kHz} kHz · Zero-Driver"),
                EngineState.Paused => "Espelhamento pausado · ~0% CPU",
                EngineState.Error => string.IsNullOrWhiteSpace(_status.LastError)
                    ? "Verifique o dispositivo de saída"
                    : _status.LastError,
                _ => "Em espera (silêncio) · ~0% CPU",
            };
        }
    }

    public string? WarningMessage
    {
        get => _warningMessage;
        set
        {
            if (SetProperty(ref _warningMessage, value))
            {
                OnPropertyChanged(nameof(HasWarning));
            }
        }
    }

    public bool HasWarning => !string.IsNullOrWhiteSpace(_warningMessage);

    public ICommand TogglePauseCommand { get; }

    public ICommand ToggleSettingsCommand { get; }

    public ICommand CloseSettingsCommand { get; }

    public ICommand ReloadDevicesCommand { get; }

    public ICommand DisableAllDestinationsCommand { get; }

    public ICommand DismissWarningCommand { get; }

    public ICommand ExitCommand { get; }

    public void CloseDspView()
    {
        SelectedDspViewModel = null;
    }

    public void TogglePause()
    {
        IsMirroringPaused = !IsMirroringPaused;
    }

    public void DisableAllDestinations()
    {
        foreach (DestinationProfile profile in _settings.Destinations.Values)
        {
            profile.Enabled = false;
        }

        _engine.DisableAllDestinations();
        _settingsStore.ScheduleSave(_settings);

        foreach (DestinationItemViewModel item in Destinations)
        {
            if (_settings.Destinations.TryGetValue(item.DeviceId, out DestinationProfile? profile))
            {
                item.RefreshFromProfile(profile, item.FriendlyName);
            }
        }

        OnPropertyChanged(nameof(ActiveDestinationsLabel));
    }

    public void Detach()
    {
        _engine.DevicesChanged -= OnEngineDevicesChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.WarningRaised -= OnEngineWarningRaised;
    }

    private void OnUserSelectedSource(AudioDeviceInfo device)
    {
        bool switched = _engine.TrySetDefaultOutputDevice(device.Id);
        if (!switched)
        {
            // Se falhar a troca via IPolicyConfig, mantém o espelhamento funcionando com aviso discreto.
            _suppressSourceSelection = true;
            try
            {
                SelectedSource = AvailableSources.FirstOrDefault(d => d.IsDefault) ?? _selectedSource;
            }
            finally
            {
                _suppressSourceSelection = false;
            }
        }
    }

    private void OnDestinationItemChanged(DestinationItemViewModel item)
    {
        DestinationProfile profile = GetOrCreateProfile(item.DeviceId, item.FriendlyName);
        profile.Enabled = item.Enabled;
        profile.Volume = item.Volume;
        profile.SyncMasterVolume = item.SyncMasterVolume;
        profile.FriendlyNameSnapshot = item.FriendlyName;

        _engine.UpdateDestinationProfile(item.DeviceId, profile);
        _settingsStore.ScheduleSave(_settings);
        OnPropertyChanged(nameof(ActiveDestinationsLabel));
    }

    private void OpenDspForDestination(DestinationItemViewModel item)
    {
        DestinationProfile profile = GetOrCreateProfile(item.DeviceId, item.FriendlyName);
        SelectedDspViewModel = new DeviceDspViewModel(
            item.DeviceId,
            item.FriendlyName,
            profile,
            _status.SampleRate,
            OnDspProfileChanged,
            CloseDspView);
    }

    private void OnDspProfileChanged(string deviceId, DestinationProfile updated)
    {
        DestinationProfile stored = GetOrCreateProfile(deviceId, updated.FriendlyNameSnapshot);
        stored.BoostEnabled = updated.BoostEnabled;
        stored.BoostDb = updated.BoostDb;
        stored.SoftLimiterEnabled = updated.SoftLimiterEnabled;
        stored.EqEnabled = updated.EqEnabled;
        stored.EqBands = updated.EqBands;

        _engine.UpdateDestinationProfile(deviceId, stored);
        _settingsStore.ScheduleSave(_settings);

        DestinationItemViewModel? item = Destinations.FirstOrDefault(
            d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
        item?.RefreshFromProfile(stored, item.FriendlyName);
    }

    private DestinationProfile GetOrCreateProfile(string deviceId, string friendlyName)
    {
        if (!_settings.Destinations.TryGetValue(deviceId, out DestinationProfile? profile))
        {
            profile = DestinationProfile.CreateDefault(friendlyName);
            _settings.Destinations[deviceId] = profile;
        }

        return profile;
    }

    private void RebuildDeviceLists(IReadOnlyList<AudioDeviceInfo> devices)
    {
        _suppressSourceSelection = true;
        try
        {
            AvailableSources.Clear();
            for (int i = 0; i < devices.Count; i++)
            {
                AvailableSources.Add(devices[i]);
            }

            AudioDeviceInfo? activeSource = ResolveActiveSource(devices);
            SelectedSource = activeSource;

            string? sourceId = activeSource?.Id;
            Destinations.Clear();

            for (int i = 0; i < devices.Count; i++)
            {
                AudioDeviceInfo device = devices[i];
                if (sourceId is not null && string.Equals(device.Id, sourceId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DestinationProfile profile = GetOrCreateProfile(device.Id, device.FriendlyName);
                Destinations.Add(new DestinationItemViewModel(
                    device.Id,
                    device.FriendlyName,
                    profile,
                    OnDestinationItemChanged,
                    OpenDspForDestination));
            }
        }
        finally
        {
            _suppressSourceSelection = false;
        }

        // Se o dispositivo aberto no DSP virou a fonte ou foi removido, volta para Saídas.
        if (_selectedDspViewModel is not null &&
            !Destinations.Any(d => string.Equals(d.DeviceId, _selectedDspViewModel.DeviceId, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedDspViewModel = null;
        }

        OnPropertyChanged(nameof(HasNoDestinations));
        OnPropertyChanged(nameof(ActiveDestinationsLabel));
    }

    private AudioDeviceInfo? ResolveActiveSource(IReadOnlyList<AudioDeviceInfo> devices)
    {
        if (!_settings.FollowWindowsDefaultSource && !string.IsNullOrWhiteSpace(_settings.SelectedSourceDeviceId))
        {
            AudioDeviceInfo? pinned = devices.FirstOrDefault(
                d => string.Equals(d.Id, _settings.SelectedSourceDeviceId, StringComparison.OrdinalIgnoreCase));
            if (pinned is not null)
            {
                return pinned;
            }
        }

        return devices.FirstOrDefault(d => d.IsDefault) ?? (devices.Count > 0 ? devices[0] : null);
    }

    private void ApplyStatusSnapshot(EngineStatusSnapshot snapshot)
    {
        _status = snapshot;
        if (_selectedDspViewModel is not null)
        {
            _selectedDspViewModel.SampleRate = snapshot.SampleRate;
        }

        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(StatusDotBrush));
        OnPropertyChanged(nameof(FooterStatusText));
        OnPropertyChanged(nameof(IsMirroringPaused));
        OnPropertyChanged(nameof(PauseButtonGlyph));
        OnPropertyChanged(nameof(PauseButtonTooltip));
    }

    private void OnEngineDevicesChanged(object? sender, IReadOnlyList<AudioDeviceInfo> devices)
    {
        _ = _dispatcher.BeginInvoke(() => RebuildDeviceLists(devices));
    }

    private void OnEngineStatusChanged(object? sender, EngineStatusSnapshot status)
    {
        _ = _dispatcher.BeginInvoke(() => ApplyStatusSnapshot(status));
    }

    private void OnEngineWarningRaised(object? sender, string message)
    {
        _ = _dispatcher.BeginInvoke(() => WarningMessage = message);
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
