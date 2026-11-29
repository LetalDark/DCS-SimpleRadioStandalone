using System;
using System.Windows.Forms;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Properties;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

/// <summary>Cual de los tres combos de la pestana Audio ha cambiado.</summary>
public enum ScRadioAudioDevice
{
    Microphone,
    Speakers,
    MicOutput
}

// SC-Radio: cambio de dispositivo de audio estando conectado. Se reinicia solo el audio afectado (AudioManager.ScRadio.cs);
// la conexion TCP, EAM y el UDP de voz siguen. Todo en el hilo de la interfaz.
public partial class MainWindowViewModel
{
    /// <summary>
    ///     Aplica en vivo el dispositivo que acaba de elegir el usuario. Devuelve true si queda el nuevo (o no habia
    ///     nada que aplicar) y false si el nuevo ha fallado y se ha vuelto al anterior: entonces el llamador tiene
    ///     que devolver el combo al anterior.
    /// </summary>
    public bool ScRadioAudioDeviceChanged(ScRadioAudioDevice which, AudioDeviceListItem previous,
        AudioDeviceListItem selected)
    {
        // Fija la seleccion en el singleton (el binding del combo hace lo mismo, pero no se sabe si antes o despues
        // de SelectionChanged).
        ScRadioSelect(which, selected);

        // Sin conexion, o con la vista previa abierta, no hay nada abierto que cambiar: vale al conectar.
        if (!IsConnected || !_audioManager.ScRadioAudioRunning || !AudioSettingsEnabled) return true;

        try
        {
            ScRadioRestart(which);
            Logger.Info($"SC-Radio audio: {which} cambiado en vivo a \"{selected}\"");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"SC-Radio audio: no se pudo usar \"{selected}\" para {which}: {ex.Message}");
        }

        // El nuevo ha fallado: se vuelve al anterior para no dejar el audio muerto.
        ScRadioSelect(which, previous);
        try
        {
            ScRadioRestart(which);
            Logger.Info($"SC-Radio audio: {which} vuelve a \"{previous}\"");
            ScRadioShowDeviceError(selected, previous);
        }
        catch (Exception ex)
        {
            // Tampoco el anterior: sin audio no sirve estar conectado.
            Logger.Error(ex, $"SC-Radio audio: tampoco se pudo recuperar \"{previous}\": {ex.Message}");
            Stop();
            ScRadioShowDeviceError(selected, previous);
        }

        return false;
    }

    private void ScRadioSelect(ScRadioAudioDevice which, AudioDeviceListItem item)
    {
        switch (which)
        {
            case ScRadioAudioDevice.Microphone: AudioInput.SelectedAudioInput = item; break;
            case ScRadioAudioDevice.Speakers: AudioOutput.SelectedAudioOutput = item; break;
            case ScRadioAudioDevice.MicOutput: AudioOutput.SelectedMicAudioOutput = item; break;
        }
    }

    private void ScRadioRestart(ScRadioAudioDevice which)
    {
        switch (which)
        {
            case ScRadioAudioDevice.Microphone: _audioManager.ScRadioRestartMicInput(); break;
            case ScRadioAudioDevice.Speakers: _audioManager.ScRadioRestartSpeakers(); break;
            case ScRadioAudioDevice.MicOutput: _audioManager.ScRadioRestartMicOutput(); break;
        }
    }

    private static void ScRadioShowDeviceError(AudioDeviceListItem wanted, AudioDeviceListItem kept)
    {
        try
        {
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = "SC-Radio",
                Heading = ScRadio.AudioDeviceFailed(wanted?.Text, kept?.Text),
                Icon = TaskDialogIcon.Warning,
                Buttons = [TaskDialogButton.OK]
            });
        }
        catch (Exception)
        {
            // el aviso es secundario
        }
    }
}
