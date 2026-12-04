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
//     Las columnas se reparten TODO el ancho (sin margenes laterales de mas) y cada radio se ensancha a su columna
//     menos 3 px (el hueco que tiene a 815: celda 163, radio 160), con tope MaxRadioWidth. Con 8 radios: 175 -> 172.
//     Con 5-6 (3 columnas de 233) o 1-3 radios el tope deja algo de aire a los lados de cada radio.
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
    public const double RadioGap = 3;
    public const double MaxRadioWidth = 190;

    // Vista compacta: la ventana se ajusta a la celda de la radio, sin margen de mas: barra de titulo (20) + celda (85, la
    // misma de la vista completa) + una linea ("Hablan en ...") pegada debajo. El ancho (185) es lo que necesita la barra de
    // titulo con el titulo, ajustes, minimizar y cerrar; la radio se ensancha a la columna menos 3 px como en la completa
    // (182). La linea se reserva siempre, para que la ventana no salte cuando aparece o desaparece el texto.
    // El intercom (tira de 310 x 35, sus medidas de siempre) tiene su propio tamano: no cabe en 185.
    public const double CompactWidth = 185;
    public const double CompactLineHeight = 17;
    public const double CompactIntercomWidth = 310;

    /// <summary>Tamano por defecto (sin tamano propio del usuario) = este factor sobre la medida logica. Pedido: +25 %.</summary>
    public const double DefaultScale = 1.25;

    public ScRadioOverlayLayout(bool[] visible) : this(visible, -1)
    {
    }

    /// <summary>
    ///     Vista compacta: solo la radio <paramref name="shownId" /> (1..10) o el intercom (0). Una sola celda,
    ///     <see cref="CompactWidth" /> de ancho (el intercom, <see cref="CompactIntercomWidth" />) y una linea debajo en vez
    ///     de la fila del intercom.
    /// </summary>
    public static ScRadioOverlayLayout ForCompact(int shownId)
    {
        var visible = new bool[MaxRadios];
        if (shownId >= 1 && shownId <= MaxRadios) visible[shownId - 1] = true;
        return new ScRadioOverlayLayout(visible, shownId);
    }

    private ScRadioOverlayLayout(bool[] visible, int compactShownId)
    {
        CompactShownId = compactShownId;
        Visible = (bool[])visible.Clone();
        var count = 0;
        foreach (var v in visible)
            if (v)
                count++;

        Count = count;
        Rows = count <= 4 ? 1 : 2;
        Columns = Math.Max(1, (count + Rows - 1) / Rows);
        if (compactShownId >= 0)
        {
            Count = 1;
            Rows = 1;
            Columns = 1;
            Width = compactShownId == 0 ? CompactIntercomWidth : CompactWidth;
            Height = TitleHeight + (compactShownId == 0 ? BottomHeight : CellHeight) + CompactLineHeight;
        }
        else
        {
            Width = Math.Max(Columns * CellWidth, TitleMinWidth);
            Height = TitleHeight + Rows * CellHeight + BottomHeight;
        }
    }

    /// <summary>Vista compacta: el id mostrado (0 = intercom); -1 = vista completa.</summary>
    public int CompactShownId { get; }

    public bool IsCompact => CompactShownId >= 0;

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

    /// <summary>Ancho de cada radio: el de su columna menos el hueco, con tope. A 815 (5 columnas) = 160, como upstream.</summary>
    public double RadioWidth => Math.Min(Width / Columns - RadioGap, MaxRadioWidth);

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
        return CompactShownId == other.CompactShownId && Visible.AsSpan().SequenceEqual(other.Visible);
    }

    public override bool Equals(object obj) => obj is ScRadioOverlayLayout other && Equals(other);

    public override int GetHashCode() => Count;
}

// SC-Radio: decisiones (puras, sin WPF) de como se aplica un tamano nuevo a la ventana del panel.
//
// Trampa de WPF (ya en la 2.4.1.0-sc.8): al cambiar la proporcion de la rejilla Windows aplica el ancho y el alto de la
// ventana en pasos separados, y el primero llega a OnRenderSizeChanged (que corrige la proporcion) con el otro valor aun
// viejo. Si el alto cambia mucho (de 2 filas a 1 fila de radios, o a la vista compacta) la correccion deshace el cambio
// y la ventana se queda con un tamano equivocado (visto: 10 -> 3 radios daba 1405 x 281 en vez de 875 x 175) y, como la
// escala se conserva entre rejillas, el error se arrastra (despues, con 8 radios, 1405 x 452 = el doble de lo normal).
internal static class ScRadioWindowResize
{
    /// <summary>Diferencia de alto (px logicos de ventana) a partir de la cual el alto viejo estorba a la correccion de proporcion.</summary>
    public const double HeightTolerance = 2;

    /// <summary>
    ///     Si hay que aplicar el tamano "exacto" (sin corregir la proporcion mientras se aplica y repitiendolo al acabar).
    ///     Con el mismo alto (de 10 a 8 radios, 2 filas en los dos casos) se deja el camino de siempre: mismo resultado, pixel a
    ///     pixel, que la 2.4.1.0-sc.8.
    /// </summary>
    public static bool NeedsExactSize(double currentHeight, double targetHeight, bool touchesCompact)
    {
        if (touchesCompact) return true;
        if (double.IsNaN(currentHeight) || double.IsInfinity(currentHeight) || currentHeight <= 0) return true;
        return Math.Abs(currentHeight - targetHeight) > HeightTolerance;
    }

    /// <summary>
    ///     Escala a conservar al cambiar de rejilla: tamano pedido (Width) entre el ancho logico anterior; nunca por debajo de 1
    ///     (el minimo es la medida logica). Sin datos validos, la de por defecto.
    /// </summary>
    public static double KeepScale(bool initial, double width, double previousLogicalWidth)
    {
        if (initial || width <= 0 || double.IsNaN(width) || double.IsInfinity(width) || previousLogicalWidth <= 0)
            return ScRadioOverlayLayout.DefaultScale;
        return Math.Max(1.0, width / previousLogicalWidth);
    }
}
