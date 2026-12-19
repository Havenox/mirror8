using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mirror8.App.ViewModels;

namespace Mirror8.App.Views;

public sealed partial class DeviceDspView : UserControl
{
    public DeviceDspView()
    {
        InitializeComponent();
    }

    private void FrequencyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: EqBandViewModel band })
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            band.CommitFrequency();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            band.IsEditingFrequency = false;
            e.Handled = true;
        }
    }

    private void FrequencyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EqBandViewModel band })
        {
            band.CommitFrequency();
        }
    }

    private void FrequencyBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box && box.IsVisible)
        {
            _ = box.Focus();
            box.SelectAll();
        }
    }
}
