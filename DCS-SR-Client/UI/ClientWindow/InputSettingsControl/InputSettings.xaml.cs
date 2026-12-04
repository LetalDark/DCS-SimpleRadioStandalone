using System.Windows;
using System.Windows.Controls;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.InputSettingsControl;

/// <summary>
///     Interaction logic for InputSettings.xaml
/// </summary>
public partial class InputSettings : UserControl
{
    public InputSettings()
    {
        InitializeComponent();
    }

    private void Rescan_OnClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(Application.Current.MainWindow,
            Properties.ScRadio.CtlRescanText, // SC-Radio: solo castellano
            Properties.ScRadio.CtlRescanTitle,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        InputDeviceManager.Instance.InitDevices();
    }
}