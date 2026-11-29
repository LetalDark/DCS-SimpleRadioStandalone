using System.Windows.Controls;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: los tres combos de la pestana Audio aplican el cambio en vivo (la logica esta en
// MainWindowViewModel.ScRadioAudio.cs).
public partial class MainWindow
{
    private bool _scRadioRevertingAudio;

    private void ScRadioAudioDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Solo cambios reales del usuario: no la carga inicial (no hay anterior), ni burbujeo, ni nuestra marcha atras.
        if (_scRadioRevertingAudio || e.OriginalSource != sender) return;
        if (e.RemovedItems.Count == 0 || e.AddedItems.Count == 0) return;
        if (DataContext is not MainWindowViewModel viewModel) return;
        if (e.RemovedItems[0] is not AudioDeviceListItem previous ||
            e.AddedItems[0] is not AudioDeviceListItem selected) return;

        var which = ReferenceEquals(sender, Mic) ? ScRadioAudioDevice.Microphone
            : ReferenceEquals(sender, Speakers) ? ScRadioAudioDevice.Speakers
            : ScRadioAudioDevice.MicOutput;

        if (viewModel.ScRadioAudioDeviceChanged(which, previous, selected)) return;

        // El dispositivo nuevo ha fallado y se ha vuelto al anterior: el combo tambien.
        _scRadioRevertingAudio = true;
        try
        {
            ((ComboBox)sender).SelectedItem = previous;
        }
        finally
        {
            _scRadioRevertingAudio = false;
        }
    }
}
