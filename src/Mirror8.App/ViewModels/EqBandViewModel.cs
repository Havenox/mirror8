using System.Globalization;
using System.Windows.Input;
using Mirror8.Core.Dsp;
using Mirror8.Core.Models;

namespace Mirror8.App.ViewModels;

internal sealed class EqBandViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private float _frequencyHz;
    private float _gainDb;
    private float _qFactor;
    private bool _isEditingFrequency;
    private string _editFrequencyText = string.Empty;
    private bool _suppressCallbacks;

    public EqBandViewModel(int index, EqBandConfig config, Action onChanged)
    {
        Index = index;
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
        set
        {
            float clamped = Math.Clamp(value, EqBandConfig.MinFrequencyHz, EqBandConfig.MaxFrequencyHz);
            if (SetProperty(ref _frequencyHz, clamped))
            {
                OnPropertyChanged(nameof(FrequencyLabel));
                if (!_suppressCallbacks)
                {
                    _onChanged();
                }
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

    public string FrequencyLabel => FrequencyParser.FormatShort(_frequencyHz);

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
        EditFrequencyText = FrequencyLabel;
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
            FrequencyHz = parsedHz;
        }

        IsEditingFrequency = false;
    }

    public void ApplyConfigSilent(EqBandConfig config)
    {
        _suppressCallbacks = true;
        try
        {
            FrequencyHz = config.FrequencyHz;
            GainDb = config.GainDb;
            QFactor = config.QFactor;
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
