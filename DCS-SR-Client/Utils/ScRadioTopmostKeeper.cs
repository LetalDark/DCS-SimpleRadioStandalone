using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: mantiene el panel por encima de ventanas que tambien son "siempre encima" y se recolocan ellas solas al
// cambiar la ventana en primer plano (Lossless Scaling, otros overlays). Cada cambio de primer plano re-afirma
// HWND_TOPMOST ahora y otras dos veces en el siguiente segundo (esas ventanas se recolocan con retraso). Un cambio nuevo
// anula los re-afirmados pendientes del anterior. Logica pura (sin WPF ni Win32): quien la usa pone `shouldAssert`
// (panel visible, no minimizado y en modo siempre-encima), `assert` (SetWindowPos sin activar) y `schedule` (un temporizador).
public sealed class ScRadioTopmostKeeper
{
    // Re-afirmados tras el inmediato, desde el cambio de primer plano.
    public static readonly TimeSpan[] RepeatDelays = { TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(800) };

    private readonly Func<bool> _shouldAssert;
    private readonly Action _assert;
    private readonly Action<TimeSpan, Action> _schedule;
    private int _generation;

    public ScRadioTopmostKeeper(Func<bool> shouldAssert, Action assert, Action<TimeSpan, Action> schedule)
    {
        _shouldAssert = shouldAssert;
        _assert = assert;
        _schedule = schedule;
    }

    /// <summary>La ventana en primer plano ha cambiado.</summary>
    public void OnForegroundChanged()
    {
        var generation = ++_generation;
        Run();
        foreach (var delay in RepeatDelays)
            _schedule(delay, () =>
            {
                if (generation == _generation) Run();
            });
    }

    /// <summary>Se cierra el panel: lo que haya pendiente ya no hace nada.</summary>
    public void Stop()
    {
        _generation++;
    }

    private void Run()
    {
        if (_shouldAssert()) _assert();
    }
}
