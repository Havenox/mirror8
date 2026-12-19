using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.App.ViewModels;

internal sealed class DeviceDspViewModel : ObservableObject
{
    private readonly Action<string, DestinationProfile> _onProfileChanged;
    private readonly DestinationProfile _baseProfile;
    private bool _boostEnabled;
    private float _boostDb;
    private bool _softLimiterEnabled;
    private bool _eqEnabled;
    private int _sampleRate;
    private int _curveVersion;
    private bool _suppressCallbacks;

    public DeviceDspViewModel(
        string deviceId,
        string deviceName,
        DestinationProfile profile,
        int sampleRate,
        Action<string, DestinationProfile> onProfileChanged,
        Action onBack)
    {
        DeviceId = deviceId;
        DeviceName = deviceName;
        _baseProfile = profile.Clone().Normalize();
        _sampleRate = sampleRate > 0 ? sampleRate : 48000;
        _onProfileChanged = onProfileChanged;

        _boostEnabled = _baseProfile.BoostEnabled;
        _boostDb = _baseProfile.BoostDb;
        _softLimiterEnabled = _baseProfile.SoftLimiterEnabled;
        _eqEnabled = _baseProfile.EqEnabled;

        Bands = [];
        // Perfis antigos permitiam frequências fora de ordem ou repetidas.
        float minimum = EqBandConfig.MinFrequencyHz;
        foreach (EqBandConfig band in _baseProfile.EqBands.OrderBy(b => b.FrequencyHz))
        {
            int remaining = DestinationProfile.BandCount - Bands.Count - 1;
            band.FrequencyHz = Math.Clamp(band.FrequencyHz, minimum, EqBandConfig.MaxFrequencyHz - remaining);
            Bands.Add(new EqBandViewModel(Bands, band, NotifyProfileChanged));
            minimum = band.FrequencyHz + 1;
        }

        BackCommand = new RelayCommand(onBack);
        ApplyFlatPresetCommand = new RelayCommand(() => ApplyPreset(EqPresetKind.Flat));
        ApplyBassPresetCommand = new RelayCommand(() => ApplyPreset(EqPresetKind.Bass));
        ApplyVocalPresetCommand = new RelayCommand(() => ApplyPreset(EqPresetKind.Vocal));
        ApplyTreblePresetCommand = new RelayCommand(() => ApplyPreset(EqPresetKind.Agudos));
        ResetCommand = new RelayCommand(ResetAllBands);
    }

    public string DeviceId { get; }

    public string DeviceName { get; }

    public ObservableCollection<EqBandViewModel> Bands { get; }

    public bool BoostEnabled
    {
        get => _boostEnabled;
        set
        {
            if (SetProperty(ref _boostEnabled, value) && !_suppressCallbacks)
            {
                NotifyProfileChanged();
            }
        }
    }

    public float BoostDb
    {
        get => _boostDb;
        set
        {
            float clamped = Math.Clamp(value, DestinationProfile.MinBoostDb, DestinationProfile.MaxBoostDb);
            if (SetProperty(ref _boostDb, clamped))
            {
                OnPropertyChanged(nameof(BoostDbText));
                if (!_suppressCallbacks)
                {
                    NotifyProfileChanged();
                }
            }
        }
    }

    public string BoostDbText => string.Create(CultureInfo.InvariantCulture, $"+{_boostDb:0.0} dB");

    public bool SoftLimiterEnabled
    {
        get => _softLimiterEnabled;
        set
        {
            if (SetProperty(ref _softLimiterEnabled, value) && !_suppressCallbacks)
            {
                NotifyProfileChanged();
            }
        }
    }

    public bool EqEnabled
    {
        get => _eqEnabled;
        set
        {
            if (SetProperty(ref _eqEnabled, value))
            {
                BumpCurve();
                if (!_suppressCallbacks)
                {
                    NotifyProfileChanged();
                }
            }
        }
    }

    public int SampleRate
    {
        get => _sampleRate;
        set
        {
            if (SetProperty(ref _sampleRate, value > 0 ? value : 48000))
            {
                BumpCurve();
            }
        }
    }

    public int CurveVersion
    {
        get => _curveVersion;
        private set => SetProperty(ref _curveVersion, value);
    }

    public ICommand BackCommand { get; }

    public ICommand ApplyFlatPresetCommand { get; }

    public ICommand ApplyBassPresetCommand { get; }

    public ICommand ApplyVocalPresetCommand { get; }

    public ICommand ApplyTreblePresetCommand { get; }

    public ICommand ResetCommand { get; }

    public EqBandConfig[] GetBandsSnapshot()
    {
        EqBandConfig[] snapshot = new EqBandConfig[Bands.Count];
        for (int i = 0; i < Bands.Count; i++)
        {
            snapshot[i] = Bands[i].ToConfig();
        }

        return snapshot;
    }

    private void ApplyPreset(EqPresetKind preset)
    {
        ReadOnlySpan<float> gains = EqPresets.GetGainsDb(preset);
        _suppressCallbacks = true;
        try
        {
            for (int i = 0; i < Bands.Count && i < gains.Length; i++)
            {
                Bands[i].GainDb = gains[i];
            }
        }
        finally
        {
            _suppressCallbacks = false;
        }

        NotifyProfileChanged();
    }

    private void ResetAllBands()
    {
        EqBandConfig[] defaults = EqPresets.ResetToFlat();
        _suppressCallbacks = true;
        try
        {
            for (int i = 0; i < Bands.Count && i < defaults.Length; i++)
            {
                Bands[i].ApplyConfigSilent(defaults[i]);
            }
        }
        finally
        {
            _suppressCallbacks = false;
        }

        NotifyProfileChanged();
    }

    private void NotifyProfileChanged()
    {
        BumpCurve();
        DestinationProfile updated = _baseProfile.Clone();
        updated.BoostEnabled = _boostEnabled;
        updated.BoostDb = _boostDb;
        updated.SoftLimiterEnabled = _softLimiterEnabled;
        updated.EqEnabled = _eqEnabled;
        updated.EqBands = GetBandsSnapshot();

        _onProfileChanged(DeviceId, updated);
    }

    private void BumpCurve()
    {
        CurveVersion++;
    }
}
