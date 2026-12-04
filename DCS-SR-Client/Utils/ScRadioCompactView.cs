using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: logica (pura, sin WPF) de la vista compacta del panel AWACS: que radio se muestra y la linea de quien habla (icono de antena y nombres).
// En compacto el panel enseña solo la radio seleccionada para transmitir (id 1..10) o el intercom (id 0) si es la
// seleccionada; debajo, una linea con las demas radios por las que se esta recibiendo ahora mismo.
public static class ScRadioCompactView
{
    /// <summary>Radio que se muestra al abrir el panel si aun no se sabe cual esta seleccionada.</summary>
    public const int DefaultShown = 1;

    /// <summary>Volumen (0..1) por debajo del cual se considera "0 %" (el control lo enseña redondeado a un entero).</summary>
    public const float MutedBelow = 0.005f;

    /// <summary>Una radio (indice = id; 0 = intercom) tal como la ve el panel. <c>Volume</c>: 0..1, el del control de la radio.</summary>
    public readonly record struct Radio(string Name, bool Available, bool Receiving, float Volume = 1f);

    /// <summary>
    ///     Radio que muestra la tarjeta compacta. Con datos de radios vigentes: la seleccionada si existe y no esta
    ///     apagada; si no (o si no hay datos: desconectado), la que se mostraba ya, mientras siga existiendo; si no, la
    ///     primera radio que exista, y si ninguna, la ultima mostrada (o la 1).
    /// </summary>
    /// <param name="selected">Radio seleccionada para transmitir (0 = intercom); fuera de rango = ninguna.</param>
    /// <param name="lastShown">La que se mostraba hasta ahora.</param>
    /// <param name="available">Por id (0..10): la radio existe y no esta apagada. Null o vacio = sin datos.</param>
    public static int ChooseShown(int selected, int lastShown, IReadOnlyList<bool> available)
    {
        var last = lastShown >= 0 && (available == null || available.Count == 0 || lastShown < available.Count)
            ? lastShown
            : DefaultShown;
        if (available == null || available.Count == 0) return last;

        if (selected >= 0 && selected < available.Count && available[selected]) return selected;
        if (last < available.Count && available[last]) return last;

        // La primera radio de verdad (el intercom, el id 0, solo se muestra si esta seleccionado).
        for (var id = 1; id < available.Count; id++)
            if (available[id])
                return id;

        return last;
    }

    /// <summary>Separador entre nombres de la linea de quien habla.</summary>
    public const string TalkingSeparator = " \u00B7 ";

    /// <summary>
    ///     Ids de las radios que cuentan en la linea de quien habla: existen, reciben ahora mismo, no son la mostrada y no
    ///     tienen el volumen al 0 %. Por orden de id.
    /// </summary>
    /// <param name="radios">Por id (0..10).</param>
    /// <param name="shown">Radio mostrada en la tarjeta.</param>
    public static List<int> TalkingIds(IReadOnlyList<Radio> radios, int shown)
    {
        var ids = new List<int>();
        if (radios == null) return ids;

        for (var id = 0; id < radios.Count; id++)
        {
            var radio = radios[id];
            if (id == shown || !radio.Available || !radio.Receiving || radio.Volume < MutedBelow) continue;
            ids.Add(id);
        }

        return ids;
    }

    /// <summary>
    ///     Orden de llegada: las que ya estaban conservan su sitio, las que dejan de recibir se quitan y las nuevas van al
    ///     final (entre ellas, por id). Asi "el primero que llego" es el primero de la lista.
    /// </summary>
    public static List<int> ArrivalOrder(IReadOnlyList<int> previous, IReadOnlyList<int> current)
    {
        var order = new List<int>();
        if (previous != null)
            foreach (var id in previous)
                if (current.Contains(id) && !order.Contains(id))
                    order.Add(id);

        foreach (var id in current)
            if (!order.Contains(id))
                order.Add(id);

        return order;
    }

    /// <summary>Nombre que se enseña de una radio: en mayusculas; sin nombre, "RADIO n".</summary>
    public static string DisplayName(Radio radio, int id)
    {
        return string.IsNullOrWhiteSpace(radio.Name)
            ? "RADIO " + id.ToString(CultureInfo.InvariantCulture)
            : radio.Name.Trim().ToUpperInvariant();
    }

    /// <summary>
    ///     Texto de la linea de quien habla, siempre en una sola fila: todos los nombres unidos con " \u00B7 " si caben en
    ///     <paramref name="maxWidth" />; si no, los primeros que caben seguidos de " +N" con las que faltan (como minimo el
    ///     primero: "EQUIPO-TERRESTRE +1"). Nunca corta un nombre a medias. Vacio si no hay nombres.
    /// </summary>
    /// <param name="names">Nombres por orden de llegada.</param>
    /// <param name="maxWidth">Ancho disponible para el texto.</param>
    /// <param name="measure">Ancho de un texto con la fuente del panel.</param>
    public static string FitTalking(IReadOnlyList<string> names, double maxWidth, Func<string, double> measure)
    {
        if (names == null || names.Count == 0) return "";

        var all = string.Join(TalkingSeparator, names);
        if (names.Count == 1 || measure(all) <= maxWidth) return all;

        for (var shown = names.Count - 1; shown >= 1; shown--)
        {
            var text = Join(names, shown) + " +" + (names.Count - shown).ToString(CultureInfo.InvariantCulture);
            if (measure(text) <= maxWidth) return text;
        }

        // Ni el primero con "+N" cabe: se deja asi (la interfaz lo recorta con puntos suspensivos como ultimo recurso).
        return Join(names, 1) + " +" + (names.Count - 1).ToString(CultureInfo.InvariantCulture);
    }

    private static string Join(IReadOnlyList<string> names, int count)
    {
        return string.Join(TalkingSeparator, names.Take(count));
    }
}

// SC-Radio: el modo compacto y donde se recuerda. La lectura y la escritura se inyectan (en el programa son el ajuste
// ScRadioCompactView de global.cfg), para poder probar que se alterna y que se recuerda sin tocar el cfg real.
public sealed class ScRadioCompactMode
{
    private readonly Func<bool> _read;
    private readonly Action<bool> _write;

    public ScRadioCompactMode(Func<bool> read, Action<bool> write)
    {
        _read = read;
        _write = write;
    }

    public bool IsCompact => _read();

    /// <summary>Alterna completo y compacto, lo guarda y devuelve el modo nuevo.</summary>
    public bool Toggle()
    {
        var value = !_read();
        _write(value);
        return value;
    }
}
