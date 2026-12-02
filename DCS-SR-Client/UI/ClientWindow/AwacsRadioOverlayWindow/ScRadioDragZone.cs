using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: decide si un clic con el boton izquierdo en el panel de radios arrastra la ventana. Arrastra desde cualquier
// hueco (fondo, marco, textos, etiquetas); no arrastra desde un control con el que se interactua: botones, deslizadores,
// cajas de texto editables (y los spinners, que llevan botones y caja), pestanas y listas desplegables. Lo que no es un
// control pero reacciona al clic (el LED y el texto de frecuencia, que seleccionan la radio) se marca con
// ScRadioDragZone.NoDrag="True".
public static class ScRadioDragZone
{
    public static readonly DependencyProperty NoDragProperty = DependencyProperty.RegisterAttached(
        "NoDrag", typeof(bool), typeof(ScRadioDragZone), new PropertyMetadata(false));

    public static bool GetNoDrag(DependencyObject element) => (bool)element.GetValue(NoDragProperty);

    public static void SetNoDrag(DependencyObject element, bool value) => element.SetValue(NoDragProperty, value);

    /// <summary>
    ///     true si un clic izquierdo cuyo origen es <paramref name="source" /> debe arrastrar la ventana: no viene de un
    ///     control interactivo ni de otra ventana (el desplegable de la lista de nicks, que llega por el arbol logico).
    /// </summary>
    public static bool ShouldDrag(DependencyObject source, Visual window)
    {
        if (source == null || IsInteractive(source)) return false;
        return source is not Visual visual || PresentationSource.FromVisual(visual) == PresentationSource.FromVisual(window);
    }

    /// <summary>
    ///     true si el origen del clic es un control interactivo (o esta dentro de uno): ahi no se arrastra la ventana.
    /// </summary>
    public static bool IsInteractive(DependencyObject source)
    {
        for (var current = source; current != null; current = ParentOf(current))
        {
            if (current is ButtonBase // Button, RepeatButton, ToggleButton...
                or RangeBase // Slider, ScrollBar
                or TextBoxBase
                or PasswordBox
                or ComboBox
                or TabItem
                or ListBoxItem
                or Thumb
                or ResizeGrip)
                return true;

            if (GetNoDrag(current)) return true;
        }

        return false;
    }

    // Visual si lo hay; para elementos de contenido (un Run dentro de un TextBlock) el arbol logico.
    private static DependencyObject ParentOf(DependencyObject current)
    {
        if (current is Visual or Visual3D)
            return VisualTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;

        if (current is FrameworkContentElement contentElement)
            return contentElement.Parent;

        return LogicalTreeHelper.GetParent(current);
    }
}
