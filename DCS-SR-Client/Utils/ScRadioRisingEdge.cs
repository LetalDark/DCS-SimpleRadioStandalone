namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: flanco de subida de un atajo sondeado cada 40 ms: devuelve true solo en el sondeo en que la tecla pasa de
// suelta a pulsada, asi una pulsacion (corta o mantenida) hace una sola accion y la siguiente pulsacion otra, sin filtro
// de tiempo. Logica pura (sin WPF).
public sealed class ScRadioRisingEdge
{
    private bool _wasActive;

    /// <summary>Estado de la tecla en este sondeo; true si acaba de pulsarse.</summary>
    public bool Update(bool active)
    {
        var rising = active && !_wasActive;
        _wasActive = active;
        return rising;
    }
}
