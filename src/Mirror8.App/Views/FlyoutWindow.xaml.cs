using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mirror8.App.Interop;
using Mirror8.App.ViewModels;

namespace Mirror8.App.Views;

public sealed partial class FlyoutWindow : Window
{
    private const double FlyoutWidth = 392.0;
    private const double MinFlyoutHeight = 380.0;
    private const double MaxFlyoutHeight = 560.0;
    private const int ToggleDebounceMs = 180;

    private readonly MainViewModel _viewModel;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _allowClose;

    internal FlyoutWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Destinations.CollectionChanged += (_, _) => UpdateAdaptiveHeight();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        bool acrylicOk = DwmAcrylicHelper.TryEnableAcrylic(this);
        if (!acrylicOk)
        {
            GlassShell.Background = (Brush)FindResource("GlassFallbackBrush");
        }
    }

    public void ToggleFromTray()
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }

        // Debounce de 180 ms evita que clique no ícone da bandeja reabra logo após Deactivated.
        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < ToggleDebounceMs)
        {
            return;
        }

        ShowFlyout();
    }

    public void ShowFlyout()
    {
        bool wasVisible = IsVisible;
        UpdateAdaptiveHeight();
        TrayPlacementHelper.PositionNearTray(this, Width, Height);

        if (!wasVisible)
        {
            FlyoutContent.Opacity = 0.0;
            SlideTransform.Y = 12.0;
            Show();
            // Re-aplica após Show() para garantir DPI exato em monitores secundários com escala distinta.
            TrayPlacementHelper.PositionNearTray(this, Width, Height);
        }

        _ = Activate();
        _ = Focus();

        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        Duration duration = new(TimeSpan.FromMilliseconds(160));

        DoubleAnimation fadeIn = new(0.0, 1.0, duration) { EasingFunction = ease };
        DoubleAnimation slideUp = new(12.0, 0.0, duration) { EasingFunction = ease };

        FlyoutContent.BeginAnimation(OpacityProperty, fadeIn);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    public void HideFlyout()
    {
        if (!IsVisible)
        {
            return;
        }

        _viewModel.IsSettingsOpen = false;
        Hide();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HideFlyout();
            return;
        }

        base.OnClosing(e);
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        _lastDeactivatedUtc = DateTime.UtcNow;
        HideFlyout();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        if (_viewModel.IsSettingsOpen)
        {
            _viewModel.IsSettingsOpen = false;
            e.Handled = true;
            return;
        }

        if (_viewModel.IsDspViewOpen)
        {
            _viewModel.CloseDspView();
            e.Handled = true;
            return;
        }

        HideFlyout();
        e.Handled = true;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDspViewOpen))
        {
            UpdateAdaptiveHeight();
            if (IsVisible)
            {
                TrayPlacementHelper.PositionNearTray(this, Width, Height);
            }
        }
    }

    private void UpdateAdaptiveHeight()
    {
        Width = FlyoutWidth;
        if (_viewModel.IsDspViewOpen)
        {
            Height = 540.0;
            return;
        }

        int count = Math.Max(1, _viewModel.Destinations.Count);
        double desired = 210.0 + (count * 84.0);
        Height = Math.Clamp(desired, MinFlyoutHeight, MaxFlyoutHeight);
    }
}
