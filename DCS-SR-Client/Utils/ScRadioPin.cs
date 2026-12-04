using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: "Fijar radio" (accion de Controls). Interruptor: al activarlo fija la radio seleccionada en ese momento; mientras
// esta fijada, la radio seleccionada para transmitir no cambia (ni por los atajos de seleccionar radio, ni por clic en el
// panel); al volver a pulsarlo se suelta. No se guarda: arranca suelta. Logica pura (sin WPF), con un unico estado
// compartido (Instance) que consultan RadioHelper.SelectRadio, el intercom del panel y el sincronizador de radios.
public sealed class ScRadioPinState
{
    public static ScRadioPinState Instance { get; } = new();

    private readonly object _lock = new();
    private volatile int _pinnedId = -1;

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

    /// <summary>Se puede seleccionar esta radio: nada fijado, o es la propia radio fijada (no cambia nada).</summary>
    public bool AllowsSelect(int radioId)
    {
        var pinned = _pinnedId;
        return pinned < 0 || radioId == pinned;
    }

    /// <summary>Radio seleccionada tras pedir <paramref name="requested" /> estando <paramref name="current" /> seleccionada.</summary>
    public int ResolveSelection(int current, int requested) => AllowsSelect(requested) ? requested : current;
}
