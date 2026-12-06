using System;
using System.Collections.Generic;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: "Fijar radio" (accion de Controls). Interruptor: al activarlo fija la radio seleccionada en ese momento; mientras
// esta fijada, la radio seleccionada para transmitir no cambia (ni por los atajos de seleccionar radio, ni por clic en el
// panel); al volver a pulsarlo se suelta. Apagar la radio fijada (boton ON/OFF o tecla) la suelta, y al restaurar la memoria
// de radios nunca queda una radio fijada y apagada. Si se guarda: la memoria de radios apunta cual esta fijada y la vuelve a fijar
// al reconectar (ScRadioRadioMemoryRadios); al desconectar el panel la suelta, y sin memoria (lista de radios que impone el
// servidor) arranca suelta. Cuando una seleccion
// se rechaza por la fijada se avisa con SelectionRejected y el panel hace parpadear el nombre de la radio fijada.
// Logica pura (sin WPF), con un unico estado compartido (Instance) que consultan RadioHelper.SelectRadio, el intercom del
// panel y el sincronizador de radios. En la vista compacta del panel, con una radio fijada, las teclas de radio y siguiente /
// anterior no se rechazan: cambian la radio que se VE (ScRadioPinView), no la seleccionada.
public sealed class ScRadioPinState
{
    /// <summary>Un atajo mantenido pulsado repite la seleccion cada ~40 ms: dentro de este hueco cuenta como la misma pulsacion.</summary>
    public const int RepeatGapMs = 300;

    private readonly Func<long> _clockMs;
    private readonly object _lock = new();
    private volatile int _pinnedId = -1;
    private volatile int _generation;
    private long _lastRejectMs = long.MinValue / 2;

    public ScRadioPinState(Func<long> clockMs = null)
    {
        _clockMs = clockMs ?? (() => Environment.TickCount64);
    }

    public static ScRadioPinState Instance { get; } = new();

    /// <summary>
    ///     Una seleccion se ha rechazado por la radio fijada; el argumento es esa radio (0 = intercom). Se lanza desde el hilo que
    ///     pulso la tecla (no el de la interfaz) y una sola vez por pulsacion.
    /// </summary>
    public event Action<int> SelectionRejected;

    /// <summary>Hay una radio fijada.</summary>
    public bool IsPinned => _pinnedId >= 0;

    /// <summary>Radio fijada (0 = intercom); -1 si ninguna.</summary>
    public int PinnedId => _pinnedId;

    /// <summary>Esta es la radio fijada.</summary>
    public bool IsPinnedRadio(int radioId) => radioId >= 0 && _pinnedId == radioId;

    /// <summary>Cuenta cada vez que cambia la radio fijada (se fija, se suelta): quien recuerda algo "de esta fijada" lo invalida con ella.</summary>
    public int Generation => _generation;

    /// <summary>
    ///     Interruptor: suelta si estaba fijada; si no, fija <paramref name="selected" /> (la radio seleccionada ahora).
    ///     Sin radio seleccionada (negativa: desconectado) no fija nada. Devuelve si queda fijada.
    /// </summary>
    public bool Toggle(int selected)
    {
        lock (_lock)
        {
            if (_pinnedId >= 0)
            {
                _pinnedId = -1;
                _generation++;
            }
            else if (selected >= 0)
            {
                _pinnedId = selected;
                _generation++;
            }

            return _pinnedId >= 0;
        }
    }

    /// <summary>Suelta la radio (p. ej. al desconectar).</summary>
    public void Release()
    {
        lock (_lock)
        {
            if (_pinnedId >= 0) _generation++;
            _pinnedId = -1;
        }
    }

    /// <summary>
    ///     Suelta la radio fijada si es <paramref name="radioId" /> y esta apagada (<paramref name="off" />): una radio fijada se
    ///     queda seleccionada, pero no fijada. Devuelve si la solto.
    /// </summary>
    public bool ReleaseIfOff(int radioId, bool off)
    {
        lock (_lock)
        {
            if (!off || radioId < 0 || _pinnedId != radioId) return false;

            _pinnedId = -1;
            _generation++;
            return true;
        }
    }

    /// <summary>Se puede seleccionar esta radio: nada fijado, o es la propia radio fijada (no cambia nada).</summary>
    public bool AllowsSelect(int radioId)
    {
        var pinned = _pinnedId;
        return pinned < 0 || radioId == pinned;
    }

    /// <summary>
    ///     Como <see cref="AllowsSelect" />, pero si se rechaza por la radio fijada lo avisa (<see cref="SelectionRejected" />).
    ///     Es lo que usan las selecciones pedidas por el usuario (tecla de radio, panel, intercom).
    /// </summary>
    public bool TrySelect(int radioId)
    {
        if (AllowsSelect(radioId)) return true;

        NotifyRejected();
        return false;
    }

    /// <summary>
    ///     Avisa de que se rechazo una seleccion por la radio fijada (siguiente / anterior, que prueban radio por radio y avisan una
    ///     sola vez). Sin radio fijada no hace nada. Una repeticion de la misma pulsacion (menos de
    ///     <see cref="RepeatGapMs" /> desde el ultimo rechazo) no vuelve a avisar.
    /// </summary>
    public void NotifyRejected()
    {
        var pinned = _pinnedId;
        if (pinned < 0) return;

        bool notify;
        lock (_lock)
        {
            var now = _clockMs();
            notify = now - _lastRejectMs > RepeatGapMs;
            _lastRejectMs = now;
        }

        if (notify) SelectionRejected?.Invoke(pinned);
    }

    /// <summary>Radio seleccionada tras pedir <paramref name="requested" /> estando <paramref name="current" /> seleccionada.</summary>
    public int ResolveSelection(int current, int requested) => AllowsSelect(requested) ? requested : current;
}

// SC-Radio: parpadeo del nombre de la radio fijada cuando una seleccion se rechaza: 2 veces en ~0,9 s. En cada una el fondo de la
// etiqueta pasa al amarillo de la fijada con el texto oscuro, y vuelve. Aqui solo el calendario (puro); lo pinta ScRadioPinColor.
public static class ScRadioPinBlink
{
    public const int Blinks = 2;
    public const int OnMs = 225;
    public const int OffMs = 225;

    /// <summary>Duracion total del aviso.</summary>
    public static int TotalMs => Blinks * (OnMs + OffMs);

    /// <summary>Cambios de estado en orden: (milisegundos desde el aviso, encendido). Empieza encendido y acaba apagado.</summary>
    public static IReadOnlyList<(int Ms, bool On)> Steps()
    {
        var steps = new List<(int Ms, bool On)>();
        for (var i = 0; i < Blinks; i++)
        {
            var start = i * (OnMs + OffMs);
            steps.Add((start, true));
            steps.Add((start + OnMs, false));
        }

        return steps;
    }
}

// SC-Radio: radio que se VE en la vista compacta del panel cuando hay una radio fijada. La fijada manda sobre la seleccion (el
// PTT sale siempre por ella), pero en compacto solo se ve una radio: con esto las teclas de radio N y siguiente / anterior
// (incluidas las apagadas) pasan a otra radio SIN tocar la seleccionada, para encenderla o ajustar su volumen y escucharla. La
// tecla "Encender/apagar radio" y los controles de la tarjeta actuan sobre la radio visible. Pulsar el PTT devuelve la vista a la
// fijada. Nada la guarda en disco ni en la memoria de radios: solo existe con el panel compacto a la vista y la radio fijada (al soltarla, al salir de
// compacto, al ocultar el panel o al desconectar se ve la seleccionada). Sin fijada o en vista completa no hace nada (Active =
// false) y todo funciona como siempre. Logica pura (sin WPF); Instance lo comparten RadioHelper, el PTT y el panel.
public sealed class ScRadioPinView
{
    private readonly ScRadioPinState _pin;
    private readonly object _lock = new();
    private volatile bool _compact;
    private volatile int _viewId = -1;
    private int _viewGeneration;

    public ScRadioPinView(ScRadioPinState pin)
    {
        _pin = pin;
    }

    public static ScRadioPinView Instance { get; } = new(ScRadioPinState.Instance);

    /// <summary>El panel esta en vista compacta y a la vista (lo pone el panel); al quitarlo se olvida la vista.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            _compact = value;
            if (!value) Reset();
        }
    }

    /// <summary>La vista puede separarse de la seleccionada: panel compacto a la vista y una radio fijada.</summary>
    public bool Active => _compact && _pin.IsPinned;

    /// <summary>La vista vuelve a la radio fijada (PTT pulsado).</summary>
    public void Reset() => _viewId = -1;

    /// <summary>
    ///     Radio que se ve: la elegida con las teclas si sigue valida (misma fijada, la radio existe), si no la seleccionada.
    /// </summary>
    /// <param name="selected">Radio seleccionada para transmitir.</param>
    /// <param name="exists">Por id: la radio existe (apagada o no). Null = no se comprueba.</param>
    public int Viewed(int selected, IReadOnlyList<bool> exists = null)
    {
        var id = _viewId;
        if (id < 0) return selected;

        lock (_lock)
        {
            id = _viewId;
            if (id < 0) return selected;

            var valid = Active
                        && _viewGeneration == _pin.Generation
                        && (exists == null || (id < exists.Count && exists[id]));
            if (valid) return id;

            _viewId = -1;
            return selected;
        }
    }

    /// <summary>
    ///     Tecla de radio N (id; 0 = intercom). Con la vista activa la consume: ve esa radio si existe (apagada o no; si no existe
    ///     no pasa nada) y NO toca la seleccionada. Devuelve si la consumio (false = comportamiento de siempre).
    /// </summary>
    public bool Show(int radioId, IReadOnlyList<bool> exists)
    {
        if (!Active) return false;

        if (exists != null && radioId >= 0 && radioId < exists.Count && exists[radioId]) Set(radioId);
        return true;
    }

    /// <summary>
    ///     Siguiente (+1) / anterior (-1) desde la radio que se ve, dando la vuelta, entre las radios que existen (apagadas o no;
    ///     nunca el intercom). Devuelve si lo consumio (false = comportamiento de siempre).
    /// </summary>
    public bool Step(int selected, int delta, IReadOnlyList<bool> exists)
    {
        if (!Active) return false;

        var from = Viewed(selected, exists);
        Set(Next(from, delta, exists));
        return true;
    }

    /// <summary>
    ///     Radio a la que se pasa desde <paramref name="from" /> (0..n-1; el intercom, 0, solo como punto de partida) avanzando
    ///     <paramref name="delta" /> (+1 / -1) con la vuelta; la propia radio si no hay otra.
    /// </summary>
    public static int Next(int from, int delta, IReadOnlyList<bool> exists)
    {
        if (exists == null || exists.Count < 2 || delta == 0) return from;

        var n = exists.Count;
        var step = delta > 0 ? 1 : -1;
        var pos = from;
        for (var i = 1; i < n; i++)
        {
            pos += step;
            if (pos >= n) pos = 1;
            else if (pos < 1) pos = n - 1;

            if (exists[pos]) return pos;
        }

        return from;
    }

    private void Set(int radioId)
    {
        lock (_lock)
        {
            // la fijada es "ninguna vista aparte"; ver la misma radio de la que se parte no cambia nada
            if (!_pin.IsPinned || _pin.IsPinnedRadio(radioId))
            {
                _viewId = -1;
                return;
            }

            _viewGeneration = _pin.Generation;
            _viewId = radioId;
        }
    }
}
