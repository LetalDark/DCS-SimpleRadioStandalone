using System;
using System.Collections.Generic;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: boton ON/OFF de cada radio del panel. Una radio apagada no recibe ni transmite y el servidor la ve como DISABLED;
// en el cliente conserva su modulacion (DCSRadio.scRadioOff). Logica pura (sin WPF ni singletons): las reglas de cuando se
// puede apagar y el filtro de lo que se transmite. El pegamento (el boton, el estado real) esta en RadioHelper y en el panel.
public static class ScRadioPower
{
    /// <summary>Texto del boton con la radio encendida / apagada (es el estado, no la accion).</summary>
    public const string OnText = "ON";

    public const string OffText = "OFF";

    /// <summary>Opacidad de la tarjeta de una radio apagada (la misma que una barra desactivada).</summary>
    public const double OffOpacity = 0.4;

    /// <summary>
    ///     Numero que muestra el contador de gente de una radio del panel: los demas en la frecuencia mas tu (el cliente local
    ///     cuenta). 0 = sin contador: radio apagada, sin conexion al servidor o contador desactivado en el servidor.
    ///     ClientStateSingleton.ClientsOnFreq no cuenta al cliente local y no cambia: se suma solo al mostrarlo.
    /// </summary>
    public static int TunedCountShown(bool off, bool connected, bool serverShowsCount, int othersOnFreq) =>
        off || !connected || !serverShowsCount ? 0 : othersOnFreq + 1;

    /// <summary>Modulacion con la que el resto de clientes y el servidor ven una radio: DISABLED si esta apagada.</summary>
    public static Modulation ModulationSeenByOthers(Modulation modulation, bool off) =>
        off ? Modulation.DISABLED : modulation;

    /// <summary>
    ///     Radios reales (no el intercom ni las que no existen) que estan encendidas ahora. El intercom no cuenta.
    /// </summary>
    public static int CountOn(DCSRadio[] radios)
    {
        var count = 0;
        if (radios == null) return count;

        for (var id = 1; id < radios.Length; id++)
        {
            var radio = radios[id];
            if (radio != null && IsRealRadio(radio.modulation) && !radio.scRadioOff) count++;
        }

        return count;
    }

    /// <summary>Una radio de verdad: existe y no es el intercom.</summary>
    public static bool IsRealRadio(Modulation modulation) =>
        modulation != Modulation.DISABLED && modulation != Modulation.INTERCOM;

    /// <summary>
    ///     Se puede apagar esta radio ahora (esta encendida). Solo una radio real (no el intercom, ni una que no existe) y
    ///     mientras quede otra encendida: la ultima radio encendida no se apaga. Valen la seleccionada y la fijada.
    ///     <paramref name="onCount" /> = radios reales encendidas ahora (<see cref="CountOn" />), esta incluida.
    /// </summary>
    public static bool CanSwitchOff(int radioId, Modulation modulation, int onCount) =>
        radioId > 0 && IsRealRadio(modulation) && onCount > 1;

    /// <summary>
    ///     El boton y la tecla hacen algo: encender una radio apagada siempre se puede (si existe); apagarla, solo si
    ///     <see cref="CanSwitchOff" />.
    /// </summary>
    public static bool CanToggle(bool off, int radioId, Modulation modulation, int onCount) =>
        radioId > 0 && IsRealRadio(modulation) && (off || CanSwitchOff(radioId, modulation, onCount));

    /// <summary>
    ///     Quita de las radios por las que se transmite las que estan apagadas (la seleccionada, las de transmision
    ///     simultanea y el intercom). <paramref name="sendingOn" /> es la radio que se marca como "transmitiendo": si la
    ///     quitada era esa pasa a la primera que queda, y a -1 si no queda ninguna.
    /// </summary>
    public static List<DCSRadio> FilterTransmitting(List<DCSRadio> candidates, DCSRadio[] allRadios, ref int sendingOn)
    {
        if (candidates == null || candidates.Count == 0) return candidates;

        var kept = candidates.Where(radio => radio != null && !radio.scRadioOff).ToList();
        if (kept.Count == candidates.Count) return candidates;

        if (kept.Count == 0)
        {
            sendingOn = -1;
            return kept;
        }

        var current = allRadios != null && sendingOn >= 0 && sendingOn < allRadios.Length ? allRadios[sendingOn] : null;
        if (current == null || current.scRadioOff || !kept.Contains(current))
            sendingOn = allRadios == null ? -1 : Array.IndexOf(allRadios, kept[0]);

        return kept;
    }
}
