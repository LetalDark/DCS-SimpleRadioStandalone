using System.Collections.Generic;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: quien esta en la frecuencia de una radio del panel (sin WPF ni singletons, para probarlo). Es la unica fuente del
// contador de gente (ClientStateSingleton.ClientsOnFreq y ScRadioTunedCountShown) y de la lista de jugadores que se abre al
// pulsarlo: el numero de filas de la lista y el del contador salen de la misma lista, asi que no pueden diferir.
public static class ScRadioTunedList
{
    /// <summary>
    ///     Los demas clientes (identificador) que oyen <paramref name="frequency" /> con <paramref name="modulation" />: la logica de
    ///     siempre de ClientsOnFreq (coalicion si el servidor la aplica, salvo en frecuencias globales; y alguna de sus radios
    ///     tiene que poder oirla). El cliente local (<paramref name="selfGuid" />) no entra.
    /// </summary>
    public static List<string> OthersOnFreq(IEnumerable<KeyValuePair<string, SRClientBase>> clients, string selfGuid,
        double frequency, Modulation modulation, bool global, bool coalitionSecurity, int mySide, uint currentUnitId)
    {
        var others = new List<string>();

        foreach (var client in clients)
        {
            if (client.Key.Equals(selfGuid)) continue;

            // check that either coalition radio security is disabled OR the coalitions match
            if (!(global || !coalitionSecurity || client.Value.Coalition == mySide)) continue;

            var radioInfo = client.Value.RadioInfo;
            if (radioInfo == null) continue;

            var receivingRadio = radioInfo.CanHearTransmission(frequency,
                modulation,
                0,
                false,
                currentUnitId,
                new List<int>(),
                out _,
                out _);

            //only send if we can hear!
            if (receivingRadio != null) others.Add(client.Key);
        }

        return others;
    }

    /// <summary>
    ///     Filas de la lista de jugadores de una radio: tu primero y despues los demas de la frecuencia. Vacia si el contador
    ///     no se muestra (radio apagada, sin conexion o contador desactivado en el servidor). Su longitud es siempre el numero
    ///     del contador (<see cref="ScRadioPower.TunedCountShown" />).
    /// </summary>
    public static List<string> Rows(bool off, bool connected, bool serverShowsCount, string selfGuid,
        IReadOnlyCollection<string> others)
    {
        // tu no cuentas dos veces ni una fila se repite: el numero sale de las filas que de verdad se pintan
        var distinct = others.Where(guid => guid != selfGuid).Distinct().ToList();
        var count = ScRadioPower.TunedCountShown(off, connected, serverShowsCount, distinct.Count);
        var rows = new List<string>(count);
        if (count == 0) return rows;

        rows.Add(selfGuid);
        rows.AddRange(distinct);
        return rows;
    }
}
