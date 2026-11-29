using System;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Audio.Managers;

// SC-Radio: cambio de dispositivo de audio en vivo. Reinicia SOLO la pieza afectada (altavoces, salida del micro
// o captura del micro) y deja intactos la mezcla (_finalMixdown), el codificador, el UDP de voz y la conexion TCP.
// Todos los metodos se llaman desde el hilo de la interfaz (igual que StartEncoding, que ya exige hilo principal).
// Cada uno lee la seleccion actual de AudioInputSingleton / AudioOutputSingleton. Si el dispositivo nuevo falla,
// limpia lo que haya quedado a medias y relanza la excepcion: el llamador decide (volver al anterior).
public partial class AudioManager
{
    /// <summary>True si el audio esta arrancado (StartEncoding ya paso y StopEncoding no).</summary>
    public bool ScRadioAudioRunning
    {
        get
        {
            lock (lockObj)
            {
                return _finalMixdown != null;
            }
        }
    }

    /// <summary>Vuelve a abrir los altavoces con la seleccion actual. No hace nada si el audio no esta arrancado.</summary>
    public void ScRadioRestartSpeakers()
    {
        lock (lockObj)
        {
            if (_finalMixdown == null) return;

            ScRadioStopSpeakers();
            try
            {
                InitWaveOut();
            }
            catch
            {
                ScRadioStopSpeakers();
                throw;
            }
        }
    }

    /// <summary>Vuelve a abrir la salida del micro (passthrough) con la seleccion actual.</summary>
    public void ScRadioRestartMicOutput()
    {
        lock (lockObj)
        {
            if (_finalMixdown == null) return;

            ScRadioStopMicOutput();
            try
            {
                InitMicPassthrough();
            }
            catch
            {
                ScRadioStopMicOutput();
                throw;
            }
        }
    }

    /// <summary>Vuelve a abrir la captura del micro con la seleccion actual.</summary>
    public void ScRadioRestartMicInput()
    {
        lock (lockObj)
        {
            if (_finalMixdown == null) return;

            ScRadioStopMicInput();
            if (!_audioInputSingleton.MicrophoneAvailable) return;

            try
            {
                InitMicInput();
            }
            catch
            {
                ScRadioStopMicInput();
                throw;
            }
        }
    }

    private void ScRadioStopSpeakers()
    {
        try
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "SC-Radio: error al cerrar los altavoces");
        }

        _waveOut = null;
        _volumeSampleProvider = null;
        SpeakerMax = -100;
    }

    private void ScRadioStopMicOutput()
    {
        try
        {
            _micWaveOut?.Stop();
            _micWaveOut?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "SC-Radio: error al cerrar la salida del micro");
        }

        // _micWaveOutBuffer se queda: la captura solo escribe en el si _micWaveOut != null.
        _micWaveOut = null;
    }

    private void ScRadioStopMicInput()
    {
        try
        {
            // Parada voluntaria: sin el aviso "Recording Stopped" (error en el log) que es para paradas inesperadas.
            if (_wasapiCapture != null) _wasapiCapture.RecordingStopped -= WasapiCaptureOnRecordingStopped;

            // Dispose espera a que acabe el hilo de captura: despues ya nadie toca la cola ni el remuestreador.
            _wasapiCapture?.StopRecording();
            _wasapiCapture?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "SC-Radio: error al cerrar la captura del micro");
        }

        _wasapiCapture = null;

        _resampler?.Dispose(true);
        _resampler = null;

        _micInputQueue.Clear();
        MicMax = -100;
    }
}
