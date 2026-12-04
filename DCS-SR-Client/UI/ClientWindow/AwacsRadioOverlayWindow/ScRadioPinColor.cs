using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: indicador de "Fijar radio": la etiqueta con el nombre de la radio fijada cambia de color (solo color, nada mas).
// El color (amarillo dorado) esta en Themes/ScMfd.xaml, clave ScMfd.PinnedBrush; el normal es el #E7E7E7 de siempre.
internal static class ScRadioPinColor
{
    private static readonly Brush NormalBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE7, 0xE7, 0xE7)));
    private static readonly Brush FallbackPinnedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xE1, 0x4D)));

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>Pone a la etiqueta el color de fijada o el normal; solo toca la etiqueta si cambia.</summary>
    public static void Apply(TextBlock label, bool pinned)
    {
        var brush = pinned
            ? (label.TryFindResource("ScMfd.PinnedBrush") as Brush ?? FallbackPinnedBrush)
            : NormalBrush;
        if (!ReferenceEquals(label.Foreground, brush)) label.Foreground = brush;
    }
}
