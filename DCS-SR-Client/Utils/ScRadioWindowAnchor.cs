using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: rectangulo en unidades logicas de WPF (las de Window.Left/Width). Sin WPF, para poder probarlo.
internal readonly record struct ScRadioArea(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

// SC-Radio: donde queda la ventana del panel AWACS cuando cambia de tamano (otro numero de radios, vista compacta con el
// intercom...). Logica pura, sin WPF.
//
// Antes la ventana conservaba siempre la esquina de arriba a la izquierda: si estaba pegada al borde derecho o inferior de la
// pantalla y crecia, se salia. Ahora, en cada eje, si el borde de abajo / derecha estaba pegado al borde de la pantalla (y el
// otro no), ese borde es el que se queda; si no, se queda el de arriba / izquierda como siempre. Despues se recoloca para que
// quepa entera en la pantalla (si es mas grande que ella, pegada a su esquina de arriba a la izquierda).
//
// "Pantalla" = el area de trabajo del monitor donde esta la ventana (sin barra de tareas); si la ventana ya se salia de ella
// (encima de la barra de tareas), el monitor entero. Un eje cuyo tamano no cambia no se toca.
internal static class ScRadioWindowAnchor
{
    /// <summary>Hasta cuanto se considera "pegada" al borde de la pantalla (unidades logicas).</summary>
    public const double Tolerance = 8;

    private const double Epsilon = 0.5;

    public static (double Left, double Top) Resize(ScRadioArea old, double newWidth, double newHeight, ScRadioArea bounds,
        ScRadioArea work)
    {
        var inWork = old.Left >= work.Left - Epsilon && old.Right <= work.Right + Epsilon &&
                     old.Top >= work.Top - Epsilon && old.Bottom <= work.Bottom + Epsilon;
        var area = inWork ? work : bounds;

        var left = Math.Abs(newWidth - old.Width) <= Epsilon
            ? old.Left
            : Axis(old.Left, old.Width, newWidth, area.Left, area.Right);
        var top = Math.Abs(newHeight - old.Height) <= Epsilon
            ? old.Top
            : Axis(old.Top, old.Height, newHeight, area.Top, area.Bottom);
        return (left, top);
    }

    private static double Axis(double oldStart, double oldSize, double newSize, double low, double high)
    {
        var oldEnd = oldStart + oldSize;
        var nearStart = Math.Abs(oldStart - low) <= Tolerance;
        var nearEnd = Math.Abs(oldEnd - high) <= Tolerance;

        var start = nearEnd && !nearStart ? oldEnd - newSize : oldStart;
        start = Math.Min(start, high - newSize);
        return Math.Max(start, low);
    }
}
