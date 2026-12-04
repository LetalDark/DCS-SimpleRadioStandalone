using System;
using System.Globalization;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: lo que recuerda el panel AWACS de cada vista (completa y compacta): posicion de la esquina de arriba a la
// izquierda y escala (tamano de la ventana / medida logica de su rejilla). Logica pura, sin WPF.
//
// Antes las dos vistas compartian posicion y tamano: al cambiar de vista la ventana conservaba la esquina y la escala que
// tuviera. Ahora cada vista vuelve a donde estaba y con el tamano que tenia. La primera vez que se entra en una vista, sin
// nada recordado, se hace como antes: misma esquina y misma escala que la vista que se deja.
public sealed class ScRadioViewMemory
{
    /// <summary>Escala por defecto (la de siempre: +25 % sobre la medida logica).</summary>
    public const double DefaultScale = ScRadioOverlayLayout.DefaultScale;

    /// <summary>La escala nunca baja de 1 (el minimo de la ventana es la medida logica).</summary>
    public const double MinScale = 1.0;

    private ViewSlot _normal;
    private ViewSlot _compact;

    public ScRadioViewMemory(ViewSlot normal, ViewSlot compact)
    {
        _normal = normal;
        _compact = compact;
    }

    public ViewSlot Normal => _normal;
    public ViewSlot Compact => _compact;

    public ViewSlot Get(bool compact) => compact ? _compact : _normal;

    /// <summary>Guarda posicion y escala de una vista.</summary>
    public void Remember(bool compact, double left, double top, double scale)
    {
        var slot = new ViewSlot(left, top, scale);
        if (compact) _compact = slot;
        else _normal = slot;
    }

    /// <summary>
    ///     Se deja la vista que no es <paramref name="toCompact" /> (con <paramref name="left" />, <paramref name="top" /> y
    ///     <paramref name="scale" /> actuales: se recuerdan) y se entra en <paramref name="toCompact" />: devuelve donde y con
    ///     que escala ponerla. Lo que esa vista no tenga recordado sale de la vista que se deja.
    /// </summary>
    public (double Left, double Top, double Scale) SwitchTo(bool toCompact, double left, double top, double scale)
    {
        Remember(!toCompact, left, top, scale);
        var target = Get(toCompact);
        return (target.Left ?? left, target.Top ?? top, target.Scale ?? scale);
    }

    /// <summary>Posicion y escala con las que arranca la vista <paramref name="compact" /> (lo recordado, o los valores dados).</summary>
    public (double Left, double Top, double Scale) Start(bool compact, double left, double top, double scale)
    {
        var slot = Get(compact);
        return (slot.Left ?? left, slot.Top ?? top, slot.Scale ?? scale);
    }

    /// <summary>
    ///     Escala valida para una rejilla de <paramref name="logicalWidth" /> x <paramref name="logicalHeight" />: finita,
    ///     entre <see cref="MinScale" /> y lo que cabe en la pantalla (sin bajar nunca de <see cref="MinScale" />). Un valor no
    ///     valido da la escala por defecto.
    /// </summary>
    public static double FitScale(double scale, double logicalWidth, double logicalHeight, double screenWidth,
        double screenHeight)
    {
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0) scale = DefaultScale;
        var max = double.PositiveInfinity;
        if (logicalWidth > 0 && screenWidth > 0) max = Math.Min(max, screenWidth / logicalWidth);
        if (logicalHeight > 0 && screenHeight > 0) max = Math.Min(max, screenHeight / logicalHeight);
        return Math.Max(MinScale, Math.Min(scale, max));
    }

    /// <summary>
    ///     Recoloca una ventana de <paramref name="width" /> x <paramref name="height" /> para que quede entera dentro del
    ///     rectangulo de pantalla (si es mas grande que la pantalla, pegada a su esquina de arriba a la izquierda).
    /// </summary>
    public static (double Left, double Top) Clamp(double left, double top, double width, double height,
        double screenLeft, double screenTop, double screenWidth, double screenHeight)
    {
        if (double.IsNaN(left) || double.IsInfinity(left)) left = screenLeft;
        if (double.IsNaN(top) || double.IsInfinity(top)) top = screenTop;
        left = Math.Max(screenLeft, Math.Min(left, screenLeft + screenWidth - width));
        top = Math.Max(screenTop, Math.Min(top, screenTop + screenHeight - height));
        return (left, top);
    }

    /// <summary>Numero guardado en el cfg (cultura invariante); vacio, ilegible, NaN o infinito = no hay.</summary>
    public static double? ParseSaved(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
        return double.IsNaN(value) || double.IsInfinity(value) ? null : value;
    }

    /// <summary>Posicion y escala recordadas de una vista; cada dato puede faltar.</summary>
    public readonly struct ViewSlot
    {
        public ViewSlot(double? left, double? top, double? scale)
        {
            // una esquina a medias no sirve: o estan las dos o ninguna
            Left = left.HasValue && top.HasValue ? left : null;
            Top = left.HasValue && top.HasValue ? top : null;
            Scale = scale.HasValue && scale.Value >= MinScale && !double.IsInfinity(scale.Value) ? scale : null;
        }

        public double? Left { get; }
        public double? Top { get; }
        public double? Scale { get; }
    }
}
