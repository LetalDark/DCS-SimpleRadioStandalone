using System;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.RadioChannels;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.RadioOverlayWindow.PresetChannels;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

public static class RadioHelper
{
    public static void ToggleGuard(int radioId)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if ((radio.freqMode == DCSRadio.FreqMode.OVERLAY
                 || radio.guardFreqMode == DCSRadio.FreqMode.OVERLAY)
                && radio.modulation != Modulation.MIDS)
            {
                if (radio.secFreq > 0)
                    radio.secFreq = 0; // 0 indicates we want it overridden + disabled
                else
                    radio.secFreq = 1; //indicates we want it back

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }
    }

    public static void SetGuard(int radioId, bool enabled)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if ((radio.freqMode == DCSRadio.FreqMode.OVERLAY
                 || radio.guardFreqMode == DCSRadio.FreqMode.OVERLAY)
                && radio.modulation != Modulation.MIDS)
            {
                if (!enabled)
                    radio.secFreq = 0; // 0 indicates we want it overridden + disabled
                else
                    radio.secFreq = 1; //indicates we want it back

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }
    }

    public static bool UpdateRadioFrequency(double requestedValue, int radioId, bool delta = true, bool inMHz = true)
    {
        var inLimit = true;
        
        var frequency = requestedValue;
        if (inMHz) frequency *= RadioCalculator.MHz;

        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if (radio.modulation != Modulation.DISABLED
                && radio.modulation != Modulation.INTERCOM
                && radio.freqMode == DCSRadio.FreqMode.OVERLAY)
            {
                if (delta)
                {
                    switch (radio.modulation)
                    {
                        case Modulation.MIDS:
                            radio.freq = Math.Round( RadioCalculator.Link16.Validate(radio.freq + frequency) );
                            break; 
                        
                        default:
                            if (GlobalSettingsStore.Instance.ProfileSettingsStore.GetClientSettingBool(ProfileSettingsKeys
                                    .RotaryStyleIncrement))
                            {
                                // Easier to simply shift the decimal place value to the ones position for finding numeral at specific position
                                double adjustedFrequency = Math.Abs((int)Math.Round(radio.freq / frequency));

                                var deltaPosition =
                                    adjustedFrequency % 10 -
                                    adjustedFrequency % 1 /
                                    1; // calculate the value of the position where the delta will be applied
                                double rollOverValue = frequency < 0 ? 0 : 9;
                                var futureValue = frequency + radio.freq; // used for checking 10Mhz increments 

                                if (Math.Abs(frequency) <= 1000000)
                                    frequency = deltaPosition == rollOverValue ? frequency *= -9 : frequency;
                                else if (frequency < 0 && radio.freqMin > futureValue)
                                    frequency = 0;
                                else if (futureValue > radio.freqMax) frequency = 0;
                            }

                            radio.freq = (int)Math.Round(radio.freq + frequency);
                            
                            break;
                    }
                }
                else
                {
                    switch (radio.modulation)
                    {
                        case Modulation.MIDS:
                            radio.freq = RadioCalculator.Link16.ChannelToFrequency((int)requestedValue);
                            break;
                        
                        default:
                            radio.freq = (int)Math.Round(frequency);
                            break;
                    }
                    
                }

                //make sure we're not over or under a limit
                if (radio.freq > radio.freqMax)
                {
                    inLimit = false;
                    radio.freq = radio.freqMax;
                }
                else if (radio.freq < radio.freqMin)
                {
                    inLimit = false;
                    radio.freq = radio.freqMin;
                }

                //set to no channel
                radio.channel = -1;

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }

        return inLimit;
    }


    // SC-Radio: "Fijar radio" (accion de Controls): fija la radio seleccionada ahora, o la suelta si ya estaba fijada.
    public static void ScRadioTogglePin()
    {
        var info = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        ScRadioPinState.Instance.Toggle(info != null && info.IsCurrent() ? info.selected : -1);
    }

    public static bool SelectRadio(int radioId) => SelectRadio(radioId, true);

    // SC-Radio: por id (0 = intercom), la radio existe, apagada o no (la vista compacta puede ver una apagada para encenderla).
    private static bool[] ScRadioExisting(DCSPlayerRadioInfo info)
    {
        var exists = new bool[info.radios.Length];
        for (var id = 0; id < exists.Length; id++)
            exists[id] = info.radios[id] != null && info.radios[id].modulation != Modulation.DISABLED;
        return exists;
    }

    // SC-Radio: tecla de radio N con el panel compacto y una radio fijada: cambia la radio que se VE, no la seleccionada (el PTT
    // sigue saliendo por la fijada) y no avisa. Devuelve si la tecla se consumio (false = SelectRadio como siempre).
    public static bool ScRadioViewSelect(int radioId)
    {
        var info = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (!ScRadioPinView.Instance.Active || info == null || !info.IsCurrent()
            || info.control != DCSPlayerRadioInfo.RadioSwitchControls.HOTAS) return false;

        return ScRadioPinView.Instance.Show(radioId, ScRadioExisting(info));
    }

    // SC-Radio: siguiente / anterior con la vista compacta separada de la seleccionada (ver ScRadioViewSelect).
    private static bool ScRadioViewStep(DCSPlayerRadioInfo info, int delta)
    {
        return ScRadioPinView.Instance.Active && ScRadioPinView.Instance.Step(info.selected, delta, ScRadioExisting(info));
    }

    // SC-Radio: con notify, un rechazo por la radio fijada avisa al panel (parpadeo del nombre de la fijada); siguiente / anterior
    // prueban radio por radio sin avisar cada vez y avisan una sola vez al principio.
    private static bool SelectRadio(int radioId, bool notify)
    {
        // SC-Radio: con una radio fijada la seleccionada no cambia (no se selecciona otra: false, como radio no valida).
        // Una radio apagada (boton ON/OFF) SI se puede seleccionar, y no se enciende al hacerlo: sigue apagada.
        if (notify ? !ScRadioPinState.Instance.TrySelect(radioId) : !ScRadioPinState.Instance.AllowsSelect(radioId)) return false;

        var radio = GetRadio(radioId);

        if (radio != null)
            if (radio.modulation != Modulation.DISABLED
                && ClientStateSingleton.Instance.DcsPlayerRadioInfo.control ==
                DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
            {
                ClientStateSingleton.Instance.DcsPlayerRadioInfo.selected = (short)radioId;
                return true;
            }

        return false;
    }

    public static DCSRadio GetRadio(int radio)
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent() &&
            radio < dcsPlayerRadioInfo.radios.Length && radio >= 0)
            return dcsPlayerRadioInfo.radios[radio];

        return null;
    }

    public static void ToggleEncryption(int radioId)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if (radio.modulation != Modulation.DISABLED &&
                radio.modulation != Modulation.MIDS) // disabled or MIDS
                //update stuff
                if (radio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY)
                {
                    if (radio.enc)
                        radio.enc = false;
                    else
                        radio.enc = true;

                    //make radio data stale to force resysnc
                    ClientStateSingleton.Instance.LastSent = 0;
                }
    }

    public static void SetEncryptionKey(int radioId, int encKey)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null &&
            currentRadio.modulation != Modulation.DISABLED
            && currentRadio.modulation != Modulation.MIDS) // disabled & mids
            if (currentRadio.modulation != Modulation.DISABLED) // disabled
                //update stuff
                if (currentRadio.encMode ==
                    DCSRadio.EncryptionMode.ENCRYPTION_COCKPIT_TOGGLE_OVERLAY_CODE ||
                    currentRadio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY)
                {
                    if (encKey > 252)
                        encKey = 252;
                    else if (encKey < 1)
                        encKey = 1;

                    currentRadio.encKey = (byte)encKey;
                    //make radio data stale to force resysnc
                    ClientStateSingleton.Instance.LastSent = 0;
                }
    }

    public static void SelectNextRadio()
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent() &&
            dcsPlayerRadioInfo.control == DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
        {
            // SC-Radio: panel compacto con radio fijada: cambia la radio que se ve, no la seleccionada, y no avisa
            if (ScRadioViewStep(dcsPlayerRadioInfo, 1)) return;

            // SC-Radio: con la radio fijada seleccionada ninguna otra se puede elegir: se avisa una vez (parpadeo del nombre) y
            // no se prueba radio por radio
            if (ScRadioPinState.Instance.IsPinnedRadio(dcsPlayerRadioInfo.selected))
            {
                ScRadioPinState.Instance.NotifyRejected();
                return;
            }

            if (dcsPlayerRadioInfo.selected < 0
                || dcsPlayerRadioInfo.selected > dcsPlayerRadioInfo.radios.Length
                || dcsPlayerRadioInfo.selected + 1 > dcsPlayerRadioInfo.radios.Length)
            {
                SelectRadio(1);
            }
            else
            {
                int currentRadio = dcsPlayerRadioInfo.selected;

                //find next radio
                for (var i = currentRadio + 1; i < dcsPlayerRadioInfo.radios.Length; i++)
                    if (SelectRadio(i, false))
                        return;

                //search up to current radio
                for (var i = 1; i < currentRadio; i++)
                    if (SelectRadio(i, false))
                        return;
            }
        }
    }

    public static void SelectPreviousRadio()
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent() &&
            dcsPlayerRadioInfo.control == DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
        {
            // SC-Radio: igual que en SelectNextRadio
            if (ScRadioViewStep(dcsPlayerRadioInfo, -1)) return;

            if (ScRadioPinState.Instance.IsPinnedRadio(dcsPlayerRadioInfo.selected))
            {
                ScRadioPinState.Instance.NotifyRejected();
                return;
            }

            if (dcsPlayerRadioInfo.selected < 0
                || dcsPlayerRadioInfo.selected > dcsPlayerRadioInfo.radios.Length)
            {
                // SC-Radio: con una radio fijada no se cambia
                if (ScRadioPinState.Instance.TrySelect(1)) dcsPlayerRadioInfo.selected = 1;
            }
            else
            {
                int currentRadio = dcsPlayerRadioInfo.selected;

                //find previous radio
                for (var i = currentRadio - 1; i > 0; i--)
                    if (SelectRadio(i, false))
                        return;

                //search down to current radio
                for (var i = dcsPlayerRadioInfo.radios.Length; i > currentRadio; i--)
                    if (SelectRadio(i, false))
                        return;
            }
        }
    }

    public static void IncreaseEncryptionKey(int radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null) SetEncryptionKey(radioId, currentRadio.encKey + 1);
    }

    public static void DecreaseEncryptionKey(int radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null) SetEncryptionKey(radioId, currentRadio.encKey - 1);
    }

    // SC-Radio: flechas de la clave de cifrado del panel (1-252, dan la vuelta; las de los atajos siguen sin darla)
    public static void ScRadioStepEncryptionKey(int radioId, int delta)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null) SetEncryptionKey(radioId, ScRadioChannelPicker.StepKey(currentRadio.encKey, delta));
    }

    // SC-Radio: flechas anterior / siguiente del canal del panel (dan la vuelta; no dependen de que la radio sea de tipo HOTAS)
    public static void ScRadioStepChannel(int radioId, int delta)
    {
        var radio = GetRadio(radioId);
        var model = ScRadioChannelModel(radioId);
        if (radio == null || model == null) return;

        ScRadioSelectChannel(radioId, ScRadioChannelPicker.StepChannel(radio.channel, model.PresetChannels.Count, delta));
    }

    // SC-Radio: pone la radio en el canal numero <channel> (1 a n) de su lista; false si no existe.
    public static bool ScRadioSelectChannel(int radioId, int channel)
    {
        var model = ScRadioChannelModel(radioId);
        if (model == null || channel < 1 || channel > model.PresetChannels.Count) return false;

        var preset = model.PresetChannels[channel - 1];
        SelectRadioChannel(preset, radioId);
        model.SelectedPresetChannel = preset;
        return true;
    }

    private static PresetChannelsViewModel ScRadioChannelModel(int radioId)
    {
        var fixedChannels = ClientStateSingleton.Instance.FixedChannels;
        return radioId > 0 && fixedChannels != null && radioId <= fixedChannels.Length ? fixedChannels[radioId - 1] : null;
    }

    public static void SelectRadioChannel(PresetChannel selectedPresetChannel, int radioId)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if (radio.modulation != Modulation.DISABLED
                && radio.modulation != Modulation.INTERCOM
                && radio.freqMode == DCSRadio.FreqMode.OVERLAY)
            {
                radio.freq = (double)selectedPresetChannel.Value;
                radio.channel = selectedPresetChannel.Channel;

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }
    }

    public static void RadioChannelUp(int radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null && radioId > 0)
            if (currentRadio.modulation != Modulation.DISABLED
                && ClientStateSingleton.Instance.DcsPlayerRadioInfo.control ==
                DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
            {
                var fixedChannels = ClientStateSingleton.Instance.FixedChannels;

                //now get model
                if (fixedChannels != null && fixedChannels[radioId - 1] != null)
                {
                    var radioChannels = fixedChannels[radioId - 1];

                    if (radioChannels.PresetChannels.Count > 0)
                    {
                        var next = currentRadio.channel + 1;

                        if (radioChannels.PresetChannels.Count < next || currentRadio.channel < 1)
                        {
                            //set to first radio
                            SelectRadioChannel(radioChannels.PresetChannels[0], radioId);
                            radioChannels.SelectedPresetChannel = radioChannels.PresetChannels[0];
                        }
                        else
                        {
                            var preset = radioChannels.PresetChannels[next - 1];

                            SelectRadioChannel(preset, radioId);
                            radioChannels.SelectedPresetChannel = preset;
                        }
                    }
                }
            }
    }

    public static void RadioChannelDown(int radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null && radioId > 0)
            if (currentRadio.modulation != Modulation.DISABLED
                && ClientStateSingleton.Instance.DcsPlayerRadioInfo.control ==
                DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
            {
                var fixedChannels = ClientStateSingleton.Instance.FixedChannels;

                //now get model
                if (fixedChannels != null && fixedChannels[radioId - 1] != null)
                {
                    var radioChannels = fixedChannels[radioId - 1];

                    if (radioChannels.PresetChannels.Count > 0)
                    {
                        var previous = currentRadio.channel - 1;

                        if (previous < 1)
                        {
                            //set to last radio
                            SelectRadioChannel(radioChannels.PresetChannels.Last(), radioId);
                            radioChannels.SelectedPresetChannel = radioChannels.PresetChannels.Last();
                        }
                        else
                        {
                            var preset = radioChannels.PresetChannels[previous - 1];
                            //set to previous radio
                            SelectRadioChannel(preset, radioId);
                            radioChannels.SelectedPresetChannel = preset;
                        }
                    }
                }
            }
    }

    public static void SetRadioVolume(float volume, int radioId)
    {
        if (volume > 1.0)
            volume = 1.0f;
        else if (volume < 0) volume = 0;

        var currentRadio = GetRadio(radioId);

        if (currentRadio != null
            && currentRadio.modulation != Modulation.DISABLED
            && currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
            ScRadioSetVolume(currentRadio, volume);
    }

    // SC-Radio: radio sobre la que actuan las teclas de ajuste (volumen, frecuencia, cifrado, canal, guardia y encender/apagar):
    // la seleccionada; con el panel compacto y una radio fijada (vista aparte), la que se VE (ScRadioPinView). -1 = sin datos.
    // El PTT y las teclas de radio N / siguiente / anterior NO pasan por aqui: tienen su propia regla.
    public static int ScRadioKeyTarget()
    {
        var info = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (info == null || !info.IsCurrent()) return -1;

        return ScRadioPinView.Instance.Viewed(info.selected, ScRadioExisting(info));
    }

    // SC-Radio: boton ON/OFF del panel y tecla "Encender/apagar radio". Apaga la radio o la enciende; apagar vale para la
    // seleccionada (la seleccion salta a la encendida contigua) y la fijada tambien, pero no para la ultima radio encendida (ScRadioPower.CanToggle). Devuelve si hizo
    // algo. El servidor se entera en la vuelta siguiente (LastSent = 0).
    public static bool ScRadioTogglePower(int radioId)
    {
        var info = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        var radio = GetRadio(radioId);
        if (radio == null || info == null) return false;

        if (!ScRadioPower.CanToggle(radio.scRadioOff, radioId, radio.modulation, ScRadioPower.CountOn(info.radios)))
            return false;

        radio.scRadioOff = !radio.scRadioOff;

        // SC-Radio: apagar la radio fijada la suelta (queda seleccionada, pero ya no fijada)
        ScRadioPinState.Instance.ReleaseIfOff(radioId, radio.scRadioOff);

        // SC-Radio: apagar la radio seleccionada pasa la seleccion a la radio encendida contigua (nunca al intercom); si se
        // estaba hablando, la transmision se corta hasta soltar y volver a pulsar el PTT. Apagar otra no cambia la seleccion.
        if (radio.scRadioOff && info.IsCurrent() && info.selected == radioId)
        {
            var next = ScRadioPower.NextSelectionAfterOff(radioId, info.radios);
            if (next > 0)
            {
                info.selected = (short)next;
                ScRadioPttCut.Instance.CutIfTransmitting();
            }
        }

        ClientStateSingleton.Instance.LastSent = 0;
        return true;
    }

    // SC-Radio: tecla "Encender/apagar radio": conmuta la radio objetivo de las teclas (con las mismas reglas que el boton del
    // panel): apagar una que no es la seleccionada no mueve la seleccion.
    public static bool ScRadioToggleSelectedPower()
    {
        var target = ScRadioKeyTarget();
        return target >= 0 && ScRadioTogglePower(target);
    }

    // SC-Radio: el altavoz de la barra de volumen del panel silencia la radio (la barra no se mueve) o quita el silencio.
    // Solo actua si la radio existe y su volumen lo lleva el panel (el mismo caso en que se puede mover la barra).
    public static void ScRadioToggleMute(int radioId)
    {
        var radio = GetRadio(radioId);

        if (radio != null
            && radio.modulation != Modulation.DISABLED
            && radio.volMode == DCSRadio.VolumeMode.OVERLAY)
            (radio.volume, radio.scRadioMuted) = ScRadioMute.Toggle(radio.volume, radio.scRadioMuted);
    }

    // SC-Radio: cualquier cambio del volumen desde el panel o un atajo mueve la barra, y mover la barra quita el silencio.
    public static void ScRadioSetVolume(DCSRadio radio, float volume)
    {
        (radio.volume, radio.scRadioMuted) = ScRadioMute.MoveBar(volume);
    }

    public static void ToggleRetransmit(int radioId)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if (radio.rtMode == DCSRadio.RetransmitMode.OVERLAY)
            {
                radio.retransmit = !radio.retransmit;

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }
    }

    public static void SetRetransmit(int radioId, bool enabled)
    {
        var radio = GetRadio(radioId);

        if (radio != null && radioId > 0)
            if (radio.rtMode == DCSRadio.RetransmitMode.OVERLAY)
            {
                radio.retransmit = enabled;

                //make radio data stale to force resysnc
                ClientStateSingleton.Instance.LastSent = 0;
            }
    }

    public static void ToggleGlobalSimultaneousTransmission()
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            SetGlobalSimultaneousTransmission(!dcsPlayerRadioInfo.simultaneousTransmission);
        }
    }

    public static void SetGlobalSimultaneousTransmission(bool enabled)
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            dcsPlayerRadioInfo.simultaneousTransmission = enabled;

            if (!dcsPlayerRadioInfo.simultaneousTransmission)
            {
                foreach (var radioBase in dcsPlayerRadioInfo.radios)
                {
                    var radio = radioBase;
                    radio.simul = false;
                }
            }
        }
    }

    public static void ToggleSimultaneous(int radioId)
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            if (dcsPlayerRadioInfo.simultaneousTransmission)
            {
                var radio = GetRadio(radioId);

                if (radio != null && radioId > 0)
                {
                    radio.simul = !radio.simul;

                    //make radio data stale to force resysnc
                    ClientStateSingleton.Instance.LastSent = 0;
                }
            }
        }
    }

    public static void SetSimultaneous(int radioId, bool enabled)
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            if (dcsPlayerRadioInfo.simultaneousTransmission)
            {
                var radio = GetRadio(radioId);

                if (radio != null && radioId > 0)
                {
                    radio.simul = enabled;

                    //make radio data stale to force resysnc
                    ClientStateSingleton.Instance.LastSent = 0;
                }
            }
        }
    }

    public static void RadioVolumeUp(short radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null
            && currentRadio.modulation != Modulation.DISABLED
            && currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
        {
            var volume = currentRadio.volume;

            volume += 0.1f;

            if (volume > 1.0) volume = 1.0f;

            ScRadioSetVolume(currentRadio, volume);
        }
    }

    public static void RadioVolumeDown(short radioId)
    {
        var currentRadio = GetRadio(radioId);

        if (currentRadio != null
            && currentRadio.modulation != Modulation.DISABLED
            && currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
        {
            var volume = currentRadio.volume;

            volume -= 0.1f;

            if (volume < 0) volume = 0f;

            ScRadioSetVolume(currentRadio, volume);
        }
    }

    public static void SetIntercom(int chan)
    {
        var dcsPlayerRadioInfo = ClientStateSingleton.Instance.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent() &&
            dcsPlayerRadioInfo.unitId >= DCSPlayerRadioInfo.UnitIdOffset)
            try
            {
                ClientStateSingleton.Instance.IntercomOffset = chan;
                dcsPlayerRadioInfo.unitId =
                    (uint)(DCSPlayerRadioInfo.UnitIdOffset + ClientStateSingleton.Instance.IntercomOffset);

                ClientStateSingleton.Instance.LastSent = 0; //force refresh
            }
            catch (Exception)
            {
                //ignore 
            }
    }
}