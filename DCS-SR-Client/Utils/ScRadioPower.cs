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
    ///     Radio a la que pasa la seleccion al apagar la seleccionada <paramref name="offId" />: la radio encendida mas cercana
    ///     en numero, contando en circulo las radios del panel (las reales, apagadas o no; el intercom no cuenta) y con empate la
    ///     siguiente (apagar 3 con 2 y 4 encendidas -> 4). -1 si no queda ninguna encendida. Nunca devuelve el intercom.
    ///     Se llama con la radio ya apagada (<c>scRadioOff</c> = true).
    /// </summary>
    public static int NextSelectionAfterOff(int offId, DCSRadio[] radios)
    {
        if (radios == null) return -1;

        var panel = new List<int>();
        for (var id = 1; id < radios.Length; id++)
            if (radios[id] != null && IsRealRadio(radios[id].modulation))
                panel.Add(id);

        var start = panel.IndexOf(offId);
        if (start < 0) return -1;

        // de 1 en 1 hacia cada lado: el primer paso en que alguno esta encendido; a igual distancia gana la siguiente
        for (var step = 1; step <= panel.Count / 2 + 1; step++)
        {
            var next = panel[(start + step) % panel.Count];
            if (next != offId && !radios[next].scRadioOff) return next;

            var previous = panel[((start - step) % panel.Count + panel.Count) % panel.Count];
            if (previous != offId && !radios[previous].scRadioOff) return previous;
        }

        return -1;
    }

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

// SC-Radio: al apagar la radio seleccionada la seleccion salta a otra; si en ese momento se estaba hablando (PTT mantenido), la
// transmision se corta y no vuelve a salir hasta soltar y volver a pulsar el PTT (no se sigue hablando por la radio nueva sin
// querer). Logica pura: el cliente de audio avisa de si el PTT esta pulsado y pregunta si debe callar.
public sealed class ScRadioPttCut
{
    private volatile bool _held;
    private volatile bool _cut;

    public static ScRadioPttCut Instance { get; } = new();

    /// <summary>El cliente de audio avisa del estado del PTT en cada lectura de teclas. Soltarlo levanta el corte.</summary>
    public void SetPttHeld(bool held)
    {
        _held = held;
        if (!held) _cut = false;
    }

    /// <summary>La seleccion acaba de saltar por apagar la radio: si el PTT esta pulsado, se corta hasta soltarlo.</summary>
    public void CutIfTransmitting()
    {
        if (_held) _cut = true;
    }

    /// <summary>La transmision esta cortada ahora (PTT pulsado desde antes del salto, sin soltar).</summary>
    public bool IsCut => _cut;
}
