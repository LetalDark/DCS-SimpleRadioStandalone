using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: calculo (puro, sin WPF) de la rejilla del overlay AWACS segun las radios que tienen radio.
//
// Medidas LOGICAS (a escala 1), las mismas de upstream: celda de radio 163 x 85, barra de titulo 20, fila de abajo
// (intercom + opacidad + simultaneo) 35. Con 10 radios = 5 x 2 celdas = 815 x 225, como antes.
//   - 1 a 4 radios: una fila. 5 a 10: dos filas, repartidas en ceil(N/2) columnas (la ultima fila queda a la izquierda).
//   - Ancho minimo = TitleMinWidth: es lo que necesita la barra de titulo (127 de hueco de la bandera + titulo 108 +
//     icono + estado + nick + botones; medido con el tipo de letra real: ~580 normal, ~700 con el mensaje de error mas
//     largo y un nick de ~100 px) y la fila de abajo (intercom 320 + opacidad + boton 163). Con menos de 700 se cortaria.
//     Por eso 6 a 8 radios (3-4 columnas, 489-652 px) quedan centradas en 700.
//   - El tamano de ventana = escala * medida logica; la escala la fija el usuario al redimensionar y se conserva al
//     cambiar de rejilla (ver AwaRadioOverlayWindow.ScRadioApplyLayout).
internal readonly struct ScRadioOverlayLayout : IEquatable<ScRadioOverlayLayout>
{
    public const int MaxRadios = 10;
    public const double CellWidth = 163;
    public const double CellHeight = 85;
    public const double TitleHeight = 20;
    public const double BottomHeight = 35;
    public const double TitleMinWidth = 700;

    /// <summary>Tamano por defecto (sin tamano propio del usuario) = este factor sobre la medida logica. Pedido: +25 %.</summary>
    public const double DefaultScale = 1.25;

    public ScRadioOverlayLayout(bool[] visible)
    {
        Visible = (bool[])visible.Clone();
        var count = 0;
        foreach (var v in visible)
            if (v)
                count++;

        Count = count;
        Rows = count <= 4 ? 1 : 2;
        Columns = Math.Max(1, (count + Rows - 1) / Rows);
        Width = Math.Max(Columns * CellWidth, TitleMinWidth);
        Height = TitleHeight + Rows * CellHeight + BottomHeight;
    }

    /// <summary>Radios 1..10 (indice 0..9) que se muestran.</summary>
    public bool[] Visible { get; }

    public int Count { get; }
    public int Rows { get; }
    public int Columns { get; }

    /// <summary>Ancho logico del contenido (a escala 1).</summary>
    public double Width { get; }

    /// <summary>Alto logico del contenido (a escala 1).</summary>
    public double Height { get; }

    public double AspectRatio => Width / Height;

    /// <summary>Todas visibles: estado inicial y el de "no se sabe" mientras no ha habido conexion.</summary>
    public static bool[] AllVisible()
    {
        var all = new bool[MaxRadios];
        Array.Fill(all, true);
        return all;
    }

    /// <summary>Posicion (fila, columna) de la radio visible numero <paramref name="order" /> (0 = la primera visible).</summary>
    public (int Row, int Column) CellOf(int order) => (order / Columns, order % Columns);

    /// <summary>Ancho de la barra de opacidad: lo que sobra entre el intercom (320) y el boton de simultaneo (163).</summary>
    public double OpacitySliderWidth => Math.Clamp(Width - 320 - 6 - 163 - 4, 120, 280);

    public bool Equals(ScRadioOverlayLayout other)
    {
        if (Visible == null || other.Visible == null) return Visible == other.Visible;
        return Visible.AsSpan().SequenceEqual(other.Visible);
    }

    public override bool Equals(object obj) => obj is ScRadioOverlayLayout other && Equals(other);

    public override int GetHashCode() => Count;
}
