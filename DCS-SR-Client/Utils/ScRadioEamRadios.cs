using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: que radios del panel AWACS existen (no son "Sin radio") segun la lista de radios del modo EAM. Logica pura, sin WPF.
//
// Es la misma regla con la que el panel decide que tarjetas muestra ya conectado (AwacsOverlay.ScRadioReadVisible): la radio 0
// es el intercom, las radios 1..10 son las tarjetas, y una radio falta si esta fuera de la lista, es nula o su modulacion es
// DISABLED. Sirve para saber, ANTES de conectar, cuantas tarjetas habra al conectar (la lista sale del archivo del cliente).
internal static class ScRadioEamRadios
{
    public const int MaxRadios = 10;

    /// <summary>
    ///     Tarjetas 1..10 (indice 0..9) que existen en una lista de modulaciones (indice 0 = intercom; <c>null</c> = entrada
    ///     vacia). Sin ninguna tarjeta (o sin lista) devuelve <c>null</c>: igual que el panel conectado, que en ese caso no
    ///     oculta todo.
    /// </summary>
    public static bool[] Visible(IReadOnlyList<Modulation?> modulations)
    {
        if (modulations == null) return null;

        var visible = new bool[MaxRadios];
        var any = false;
        for (var i = 0; i < visible.Length; i++)
        {
            var id = i + 1;
            var modulation = id < modulations.Count ? modulations[id] : null;
            visible[i] = modulation.HasValue && modulation.Value != Modulation.DISABLED;
            any |= visible[i];
        }

        return any ? visible : null;
    }
}
