using System.Globalization;
using System.Windows.Input;
using Mirror8.Core.Models;

namespace Mirror8.App.ViewModels;

internal sealed class DestinationItemViewModel : ObservableObject
{
    private readonly Action<DestinationItemViewModel> _onChanged;
    private readonly Action<DestinationItemViewModel> _onOpenDsp;
    private bool _enabled;
    private float _volume;
    private bool _syncMasterVolume;
    private bool _boostEnabled;
    private bool _eqEnabled;
    private string _friendlyName;
    private bool _suppressCallbacks;

    public DestinationItemViewModel(
        string deviceId,
        string friendlyName,
        DestinationProfile profile,
        Action<DestinationItemViewModel> onChanged,
        Action<DestinationItemViewModel> onOpenDsp)
    {
        DeviceId = deviceId;
        _friendlyName = friendlyName;
        _onChanged = onChanged;
        _onOpenDsp = onOpenDsp;

        _enabled = profile.Enabled;
        _volume = profile.Volume;
        _syncMasterVolume = profile.SyncMasterVolume;
        _boostEnabled = profile.BoostEnabled;
        _eqEnabled = profile.EqEnabled;

        ToggleSyncCommand = new RelayCommand(() => SyncMasterVolume = !SyncMasterVolume);
        OpenDspCommand = new RelayCommand(() => _onOpenDsp(this));
    }

    public string DeviceId { get; }

    public string FriendlyName
    {
        get => _friendlyName;
        set => SetProperty(ref _friendlyName, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value) && !_suppressCallbacks)
            {
                _onChanged(this);
            }
        }
    }

    public float Volume
    {
        get => _volume;
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            if (SetProperty(ref _volume, clamped))
            {
                OnPropertyChanged(nameof(VolumePercentText));
                if (!_suppressCallbacks)
                {
                    _onChanged(this);
                }
            }
        }
    }

    public string VolumePercentText => string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(_volume * 100f):0}%");

    public bool SyncMasterVolume
    {
        get => _syncMasterVolume;
        set
        {
            if (SetProperty(ref _syncMasterVolume, value))
            {
                OnPropertyChanged(nameof(SyncTooltip));
                if (!_suppressCallbacks)
                {
                    _onChanged(this);
                }
            }
        }
    }

    public string SyncTooltip => _syncMasterVolume
        ? "Sincronizado com o volume do Windows (clique para tornar independente)"
        : "Volume independente (clique para acompanhar o volume do Windows)";

    public bool BoostEnabled
    {
        get => _boostEnabled;
        private set
        {
            if (SetProperty(ref _boostEnabled, value))
            {
                OnPropertyChanged(nameof(HasAnyDspActive));
            }
        }
    }

    public bool EqEnabled
    {
        get => _eqEnabled;
        private set
        {
            if (SetProperty(ref _eqEnabled, value))
            {
                OnPropertyChanged(nameof(HasAnyDspActive));
            }
        }
    }

    public bool HasAnyDspActive => _boostEnabled || _eqEnabled;

    public ICommand ToggleSyncCommand { get; }

    public ICommand OpenDspCommand { get; }

    public void RefreshFromProfile(DestinationProfile profile, string friendlyName)
    {
        _suppressCallbacks = true;
        try
        {
            FriendlyName = friendlyName;
            Enabled = profile.Enabled;
            Volume = profile.Volume;
            SyncMasterVolume = profile.SyncMasterVolume;
            BoostEnabled = profile.BoostEnabled;
            EqEnabled = profile.EqEnabled;
        }
        finally
        {
            _suppressCallbacks = false;
        }
    }
}
