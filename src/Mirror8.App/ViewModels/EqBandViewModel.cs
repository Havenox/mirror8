using System.Globalization;
using System.Windows.Input;
using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.App.ViewModels;

internal sealed class EqBandViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private readonly IReadOnlyList<EqBandViewModel> _bands;
    private float _frequencyHz;
    private float _gainDb;
    private float _qFactor;
    private bool _isEditingFrequency;
    private string _editFrequencyText = string.Empty;
    private bool _suppressCallbacks;

    public EqBandViewModel(IReadOnlyList<EqBandViewModel> bands, EqBandConfig config, Action onChanged)
    {
        _bands = bands;
        Index = bands.Count;
        _onChanged = onChanged;
        _frequencyHz = config.FrequencyHz;
        _gainDb = config.GainDb;
        _qFactor = config.QFactor;

        BeginEditFrequencyCommand = new RelayCommand(BeginEditFrequency);
        CommitFrequencyCommand = new RelayCommand(CommitFrequency);
        CancelEditFrequencyCommand = new RelayCommand(() => IsEditingFrequency = false);
    }

    public int Index { get; }

    public float FrequencyHz
    {
        get => _frequencyHz;
        private set
        {
            if (SetProperty(ref _frequencyHz, value))
            {
                OnPropertyChanged(nameof(FrequencyLabel));
            }
        }
    }

    public float GainDb
    {
        get => _gainDb;
        set
        {
            float clamped = Math.Clamp(value, EqBandConfig.MinGainDb, EqBandConfig.MaxGainDb);
            if (SetProperty(ref _gainDb, clamped))
            {
                OnPropertyChanged(nameof(GainLabel));
                if (!_suppressCallbacks)
                {
                    _onChanged();
                }
            }
        }
    }

    public float QFactor
    {
        get => _qFactor;
        set
        {
            float clamped = Math.Clamp(value, EqBandConfig.MinQFactor, EqBandConfig.MaxQFactor);
            if (SetProperty(ref _qFactor, clamped) && !_suppressCallbacks)
            {
                _onChanged();
            }
        }
    }

    public string FrequencyLabel => _frequencyHz % 100 == 0 && _frequencyHz >= 1000
        ? (_frequencyHz / 1000).ToString("0.#'k'", CultureInfo.InvariantCulture)
        : _frequencyHz.ToString("0", CultureInfo.InvariantCulture);

    public string GainLabel => _gainDb > 0.04f
        ? string.Create(CultureInfo.InvariantCulture, $"+{_gainDb:0.0}")
        : string.Create(CultureInfo.InvariantCulture, $"{(MathF.Abs(_gainDb) < 0.05f ? 0f : _gainDb):0.0}");

    public bool IsEditingFrequency
    {
        get => _isEditingFrequency;
        set => SetProperty(ref _isEditingFrequency, value);
    }

    public string EditFrequencyText
    {
        get => _editFrequencyText;
        set => SetProperty(ref _editFrequencyText, value);
    }

    public ICommand BeginEditFrequencyCommand { get; }

    public ICommand CommitFrequencyCommand { get; }

    public ICommand CancelEditFrequencyCommand { get; }

    public void BeginEditFrequency()
    {
        EditFrequencyText = FrequencyHz.ToString(CultureInfo.InvariantCulture);
        IsEditingFrequency = true;
    }

    public void CommitFrequency()
    {
        if (!IsEditingFrequency)
        {
            return;
        }

        if (FrequencyParser.TryParseHz(EditFrequencyText, out float parsedHz))
        {
            MoveTo(parsedHz, GainDb);
        }

        IsEditingFrequency = false;
    }

    public void MoveTo(float frequencyHz, float gainDb)
    {
        float min = Index == 0 ? EqBandConfig.MinFrequencyHz : _bands[Index - 1].FrequencyHz + 1;
        float max = Index == _bands.Count - 1 ? EqBandConfig.MaxFrequencyHz : _bands[Index + 1].FrequencyHz - 1;
        float frequency = Math.Clamp(frequencyHz, min, Math.Max(min, max));
        float gain = Math.Clamp(gainDb, EqBandConfig.MinGainDb, EqBandConfig.MaxGainDb);
        if (frequency == FrequencyHz && gain == GainDb)
        {
            return;
        }

        // Publica os dois eixos juntos para evitar um estado intermediário no áudio.
        SetValuesSilent(frequency, gain, QFactor);
        _onChanged();
    }

    public void ApplyConfigSilent(EqBandConfig config) =>
        SetValuesSilent(config.FrequencyHz, config.GainDb, config.QFactor);

    private void SetValuesSilent(float frequencyHz, float gainDb, float qFactor)
    {
        _suppressCallbacks = true;
        try
        {
            FrequencyHz = frequencyHz;
            GainDb = gainDb;
            QFactor = qFactor;
        }
        finally
        {
            _suppressCallbacks = false;
        }
    }

    public EqBandConfig ToConfig() => new()
    {
        FrequencyHz = _frequencyHz,
        GainDb = _gainDb,
        QFactor = _qFactor,
    };
}
