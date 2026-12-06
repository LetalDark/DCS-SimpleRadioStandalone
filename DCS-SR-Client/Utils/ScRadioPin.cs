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
// panel y el sincronizador de radios.
public sealed class ScRadioPinState
{
    /// <summary>Un atajo mantenido pulsado repite la seleccion cada ~40 ms: dentro de este hueco cuenta como la misma pulsacion.</summary>
    public const int RepeatGapMs = 300;

    private readonly Func<long> _clockMs;
    private readonly object _lock = new();
    private volatile int _pinnedId = -1;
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

    /// <summary>
    ///     Interruptor: suelta si estaba fijada; si no, fija <paramref name="selected" /> (la radio seleccionada ahora).
    ///     Sin radio seleccionada (negativa: desconectado) no fija nada. Devuelve si queda fijada.
    /// </summary>
    public bool Toggle(int selected)
    {
        lock (_lock)
        {
            if (_pinnedId >= 0)
                _pinnedId = -1;
            else if (selected >= 0)
                _pinnedId = selected;

            return _pinnedId >= 0;
        }
    }

    /// <summary>Suelta la radio (p. ej. al desconectar).</summary>
    public void Release()
    {
        lock (_lock)
        {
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
