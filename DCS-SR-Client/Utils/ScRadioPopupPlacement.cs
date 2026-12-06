using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: donde poner una ventanita desplegable (la rejilla de canales) para que se vea entera dentro del monitor.
// Logica pura (sin WPF, para probarla): todo en la misma unidad (pixeles de pantalla) y con el rectangulo de trabajo del
// monitor (sin barra de tareas). El Popup de WPF solo prueba "debajo" y "encima" y, si no cabe en ninguno, la deja salirse.
public static class ScRadioPopupPlacement
{
    /// <summary>Alto minimo que se intenta dejar a la ventanita aunque haya poco sitio (si pide menos, lo que pida).</summary>
    public const double MinHeight = 160;

    /// <summary>
    ///     Alto que puede tener la ventanita (<paramref name="desired" /> como mucho) para caber debajo o encima del objetivo
    ///     (rectangulo <paramref name="targetTop" />-<paramref name="targetBottom" />) dentro del area, con un hueco
    ///     <paramref name="gap" /> con el. Si no cabe entera en ninguno de los dos lados, el del lado con mas sitio (sin bajar
    ///     de <see cref="MinHeight" />).
    /// </summary>
    public static double FitHeight(double desired, double targetTop, double targetBottom, double areaTop, double areaBottom,
        double gap)
    {
        var below = areaBottom - (targetBottom + gap);
        var above = targetTop - gap - areaTop;
        var best = Math.Max(below, above);
        var area = areaBottom - areaTop;
        return Math.Min(desired, Math.Min(area, Math.Max(best, Math.Min(desired, MinHeight))));
    }

    /// <summary>
    ///     Esquina superior izquierda de la ventanita de <paramref name="width" /> x <paramref name="height" />: debajo del
    ///     objetivo si cabe; si no, encima; si no cabe en ninguno, en el lado con mas sitio y pegada al borde del area.
    ///     Horizontalmente, alineada a la izquierda del objetivo y metida en el area.
    /// </summary>
    public static (double X, double Y) Place(double targetLeft, double targetTop, double targetBottom, double width,
        double height, double areaLeft, double areaTop, double areaRight, double areaBottom, double gap)
    {
        var x = Math.Max(areaLeft, Math.Min(targetLeft, areaRight - width));

        var belowY = targetBottom + gap;
        var aboveY = targetTop - gap - height;
        double y;
        if (belowY + height <= areaBottom) y = belowY;
        else if (aboveY >= areaTop) y = aboveY;
        else y = areaBottom - belowY >= targetTop - areaTop ? areaBottom - height : areaTop;

        y = Math.Max(areaTop, Math.Min(y, areaBottom - height));
        return (x, y);
    }
}
