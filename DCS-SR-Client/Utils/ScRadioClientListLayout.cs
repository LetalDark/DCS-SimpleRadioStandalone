using System;
using System.Collections.Generic;
using System.Linq;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: logica pura de la lista "Jugadores conectados" del panel AWACS (sin WPF, para probarla): orden de las filas
// y cuantas quedan ocultas por debajo del scroll ("N mas abajo").
public static class ScRadioClientListLayout
{
    /// <summary>Alto de cada fila de la lista (el mismo valor que Height de la fila en ScRadioClientList.xaml).</summary>
    public const double RowHeight = 18;

    /// <summary>Filas visibles como maximo antes de que aparezca el scroll (MaxHeight del ScrollViewer = 14 * RowHeight).</summary>
    public const int MaxVisibleRows = 14;

    /// <summary>
    ///     Orden de la lista: tu fila siempre la primera y despues el resto por nombre (sin distinguir mayusculas ni
    ///     acentos de cultura), desempatando por identificador para que el orden no cambie entre repintados.
    /// </summary>
    public static IEnumerable<T> Order<T>(IEnumerable<T> items, Func<T, string> name, Func<T, bool> isSelf, Func<T, string> guid)
    {
        return items
            .OrderBy(item => isSelf(item) ? 0 : 1)
            .ThenBy(item => name(item) ?? "", StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => guid(item) ?? "", StringComparer.Ordinal);
    }

    /// <summary>
    ///     Filas que no se ven por debajo del area visible: lo que queda de contenido tras el viewport, en filas y redondeado
    ///     hacia arriba (una fila cortada cuenta como oculta). 0 si no hay scroll o ya se esta en el final.
    /// </summary>
    public static int HiddenBelow(double extentHeight, double viewportHeight, double verticalOffset, double rowHeight = RowHeight)
    {
        var remaining = extentHeight - viewportHeight - verticalOffset;
        // Medio punto de tolerancia por el redondeo de pixeles de WPF al final del recorrido.
        if (remaining <= 0.5 || rowHeight <= 0) return 0;
        return (int)Math.Ceiling((remaining - 0.5) / rowHeight);
    }

    /// <summary>Texto del pie ("3 mas abajo"): <paramref name="format" /> con el numero, o vacio si no queda nada por debajo.</summary>
    public static string MoreBelowText(int hidden, string format)
    {
        return hidden <= 0 ? "" : string.Format(format, hidden);
    }
}
