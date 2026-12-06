using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: logica pura de las pestanas Cif. y Can. del panel AWACS (sin WPF, para probarla): las flechas de la clave de
// cifrado y del canal (dan la vuelta) y como se agrupan los nombres de canal en la rejilla del selector.
public static class ScRadioChannelPicker
{
    /// <summary>Menor y mayor clave de cifrado (las que acepta RadioHelper.SetEncryptionKey).</summary>
    public const int KeyMin = 1;

    public const int KeyMax = 252;

    /// <summary>Clave tras un paso de <paramref name="delta" /> (+1 / -1): da la vuelta entre 252 y 1.</summary>
    public static int StepKey(int key, int delta)
    {
        if (key < KeyMin) return delta < 0 ? KeyMax : KeyMin;
        if (key > KeyMax) return KeyMax;

        var next = key + delta;
        return next > KeyMax ? KeyMin : next < KeyMin ? KeyMax : next;
    }

    /// <summary>
    ///     Lo escrito en el campo de la clave: true si son solo cifras (de 0 a 9, sin signos ni letras ni espacios) y valen de
    ///     <see cref="KeyMin" /> a <see cref="KeyMax" />.
    /// </summary>
    public static bool TryParseKey(string text, out int key)
    {
        key = 0;
        if (string.IsNullOrEmpty(text)) return false;

        var value = 0;
        foreach (var c in text)
        {
            if (c < '0' || c > '9') return false;

            value = value * 10 + (c - '0');
            if (value > KeyMax) return false; // corta antes de desbordar con "99999999999"
        }

        if (value < KeyMin) return false;

        key = value;
        return true;
    }

    /// <summary>La clave a aplicar al terminar de escribir: la escrita si es valida; si no, la que habia (<paramref name="current" />).</summary>
    public static int KeyAfterTyping(string text, int current)
    {
        return TryParseKey(text, out var key) ? key : current;
    }

    /// <summary>
    ///     Canal (1 a <paramref name="count" />) tras un paso de <paramref name="delta" /> desde <paramref name="channel" />,
    ///     dando la vuelta. Sin canal elegido (menos de 1 o fuera de la lista) el siguiente es el primero y el anterior el
    ///     ultimo. 0 si no hay canales.
    /// </summary>
    public static int StepChannel(int channel, int count, int delta)
    {
        if (count <= 0) return 0;
        if (channel < 1 || channel > count) return delta < 0 ? count : 1;

        var next = channel + delta;
        return next > count ? 1 : next < 1 ? count : next;
    }

    /// <summary>Un boton de la rejilla: el canal (1 a n, el de la lista) y lo que se escribe en el.</summary>
    public sealed record Entry(int Channel, string Label);

    /// <summary>Los botones de numero de un nombre repetido ("COMBATE-1", "COMBATE-2"... dan COMBATE con 1, 2...).</summary>
    public sealed record Group(string Name, IReadOnlyList<Entry> Numbers);

    /// <summary>
    ///     La rejilla del selector de canal. <see cref="Grouped" />: los nombres sin numero arriba a lo ancho
    ///     (<see cref="Singles" />) y debajo los agrupados (<see cref="Groups" />). Si no, <see cref="List" />: la lista de
    ///     siempre, un boton por canal.
    /// </summary>
    public sealed record Layout(
        bool Grouped,
        IReadOnlyList<Entry> Singles,
        IReadOnlyList<Group> Groups,
        IReadOnlyList<Entry> List);

    // "NOMBRE-N": todo hasta el ultimo guion y, tras el, solo cifras.
    private static readonly Regex Numbered = new(@"^(?<name>.*[^\s-])\s*-\s*(?<n>\d+)$", RegexOptions.Compiled);

    /// <summary>
    ///     Agrupa los nombres (el canal i + 1 es el de la posicion i). Un nombre "NOMBRE-N" entra en el grupo NOMBRE solo si
    ///     hay al menos dos con ese NOMBRE (ignorando mayusculas); los demas son nombres sueltos. Si no se forma ningun
    ///     grupo, la lista de siempre ("N: NOMBRE").
    /// </summary>
    public static Layout Build(IReadOnlyList<string> names)
    {
        var parsed = new List<(int Channel, string Text, string Group, string Number)>();
        for (var i = 0; i < names.Count; i++)
        {
            var text = (names[i] ?? "").Trim();
            var m = Numbered.Match(text);
            parsed.Add(m.Success
                ? (i + 1, text, m.Groups["name"].Value.Trim(), m.Groups["n"].Value)
                : (i + 1, text, null, null));
        }

        var counts = parsed.Where(p => p.Group != null)
            .GroupBy(p => p.Group, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var list = parsed.Select(p => new Entry(p.Channel, p.Channel + ": " + p.Text)).ToList();

        var grouped = parsed.Where(p => p.Group != null && counts[p.Group] >= 2).ToList();
        if (grouped.Count == 0) return new Layout(false, Array.Empty<Entry>(), Array.Empty<Group>(), list);

        var singles = parsed.Where(p => p.Group == null || counts[p.Group] < 2)
            .Select(p => new Entry(p.Channel, p.Text)).ToList();

        var groups = grouped
            .GroupBy(p => p.Group, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Group(g.First().Group, g.Select(p => new Entry(p.Channel, p.Number)).ToList()))
            .ToList();

        return new Layout(true, singles, groups, list);
    }
}
