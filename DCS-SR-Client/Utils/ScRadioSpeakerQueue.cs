using System;
using System.Collections.Generic;
using System.Linq;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: quien suena ahora mismo por una radio (clave = guid del jugador, nombre = su nick).
public readonly record struct ScRadioSpeaker(string Key, string Name, bool Secondary);

// SC-Radio: logica (pura, sin WPF) del display de una radio mientras suena alguien: los nicks de todos los que hablan a la vez por
// ESA radio, separados por ", ", sustituyendo a la frecuencia y la modulacion. Reglas:
//  - Orden por el momento en que cada uno EMPEZO su ultima transmision; el mas nuevo a la derecha. Quien vuelve a hablar cuenta como
//    nuevo (se coloca a la derecha).
//  - Caben tantos como quepan en el ancho real (se mide con la fuente del display). Si no cabe uno nuevo, sale el mas antiguo.
//  - Cada nick se queda en pantalla 1,5 s como minimo: si el que tendria que salir aun no lo ha cumplido, el nuevo espera su turno
//    (y si se calla antes de entrar, no sale).
//  - Al callarse, un nick se quita cuando cumple su 1,5 s; los demas siguen. Sin nadie, el texto es "" (el display vuelve a la
//    frecuencia y la modulacion).
//  - Un nick solo que no cabe se corta con "...".
// Se llama a Update cada pocos milisegundos con quien suena en ese instante (un jugador deja de sonar cuando pasa su ventana de
// silencio, ver ScRadioSpeakingTracker). El reloj se inyecta para poder probarlo.
public sealed class ScRadioSpeakerQueue
{
    /// <summary>Tiempo minimo que un nick se queda en pantalla.</summary>
    public const long MinShownMs = 1500;

    public const string Separator = ", ";
    public const string Ellipsis = "…";

    private sealed class Entry
    {
        public string Key;
        public string Name;
        public bool Secondary;
        public bool Active;       // suena en este momento
        public long Order;        // orden de comienzo de su ultima transmision (mayor = mas nuevo)
        public bool Shown;        // esta en el display
        public long ShownSince;   // desde cuando
    }

    private readonly Func<long> _clock;
    private readonly Func<string, double> _measure;
    private readonly List<Entry> _entries = new();
    private long _order;
    private List<Entry> _shown = new();

    /// <param name="clock">Milisegundos (monotono).</param>
    /// <param name="measure">Ancho de un texto con la fuente del display.</param>
    public ScRadioSpeakerQueue(Func<long> clock, Func<string, double> measure)
    {
        _clock = clock;
        _measure = measure;
    }

    /// <summary>Nicks que hay ahora en el display, de mas antiguo a mas nuevo.</summary>
    public IReadOnlyList<string> Shown => _shown.Select(e => e.Name).ToList();

    /// <summary>El nick mas nuevo del display es de una transmision secundaria (se pinta en rojo).</summary>
    public bool Secondary => _shown.Count > 0 && _shown[_shown.Count - 1].Secondary;

    public void Reset()
    {
        _entries.Clear();
        _shown = new List<Entry>();
    }

    /// <summary>
    ///     Actualiza la lista con quien suena ahora y devuelve el texto del display ("" si no hay que enseñar nicks).
    /// </summary>
    /// <param name="speaking">Los que suenan en este instante.</param>
    /// <param name="maxWidth">Ancho disponible para el texto.</param>
    public string Update(IEnumerable<ScRadioSpeaker> speaking, double maxWidth)
    {
        var now = _clock();

        var current = new HashSet<string>();
        if (speaking != null)
            foreach (var s in speaking)
            {
                if (s.Key == null || string.IsNullOrEmpty(s.Name) || !current.Add(s.Key)) continue;

                var entry = _entries.FirstOrDefault(e => e.Key == s.Key);
                if (entry == null)
                {
                    entry = new Entry { Key = s.Key };
                    _entries.Add(entry);
                    entry.Order = ++_order;
                }
                else if (!entry.Active)
                {
                    entry.Order = ++_order; // vuelve a hablar: cuenta como nuevo
                }

                entry.Active = true;
                entry.Name = s.Name;
                entry.Secondary = s.Secondary;
            }

        foreach (var entry in _entries)
            if (!current.Contains(entry.Key))
                entry.Active = false;

        // Callados: fuera si no estaban en pantalla o ya cumplieron su tiempo.
        _entries.RemoveAll(e => !e.Active && (!e.Shown || now - e.ShownSince >= MinShownMs));

        var shown = _entries.Where(e => e.Shown).OrderBy(e => e.Order).ToList();

        // Si el ancho se ha quedado corto (cambio de ancho), sale el mas antiguo sin esperar.
        while (shown.Count > 1 && !Fits(shown, maxWidth))
        {
            shown[0].Shown = false;
            shown.RemoveAt(0);
        }

        // Los que esperan (suenan y no estan en pantalla), por orden de comienzo.
        foreach (var waiting in _entries.Where(e => !e.Shown).OrderBy(e => e.Order).ToList())
            while (true)
            {
                var trial = shown.Append(waiting).OrderBy(e => e.Order).ToList();
                if (trial.Count == 1 || Fits(trial, maxWidth))
                {
                    waiting.Shown = true;
                    waiting.ShownSince = now;
                    shown = trial;
                    break;
                }

                // Sale el mas antiguo, solo si es mas antiguo que el que espera y ya cumplio su tiempo; si no, espera.
                var oldest = shown[0];
                if (oldest.Order < waiting.Order && now - oldest.ShownSince >= MinShownMs)
                {
                    oldest.Shown = false;
                    shown.RemoveAt(0);
                    continue;
                }

                break;
            }

        _shown = shown;
        if (shown.Count == 0) return "";

        var text = Join(shown);
        return shown.Count == 1 && _measure(text) > maxWidth ? Cut(shown[0].Name, maxWidth) : text;
    }

    private bool Fits(IReadOnlyList<Entry> entries, double maxWidth)
    {
        return _measure(Join(entries)) <= maxWidth;
    }

    private static string Join(IEnumerable<Entry> entries)
    {
        return string.Join(Separator, entries.Select(e => e.Name));
    }

    // El nick mas largo que cabe con los puntos suspensivos al final.
    private string Cut(string name, double maxWidth)
    {
        for (var length = name.Length - 1; length >= 1; length--)
        {
            var text = name.Substring(0, length).TrimEnd() + Ellipsis;
            if (_measure(text) <= maxWidth) return text;
        }

        return Ellipsis;
    }
}
