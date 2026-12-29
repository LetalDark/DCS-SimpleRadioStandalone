using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Themes;

// SC-Radio: ayudas del tema MFD (Themes/ScMfd.xaml). Todo el codigo del tema vive aqui y en ese XAML,
// para no tocar el C# de upstream (el panel AWACS solo cambia referencias de estilo en su XAML).

// Marco de esquinas cortadas (biseladas). Solo dibuja; se coloca detras del contenido en las plantillas.
public class ScRadioChamfer : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CutTopLeftProperty = DependencyProperty.Register(
        nameof(CutTopLeft), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CutTopRightProperty = DependencyProperty.Register(
        nameof(CutTopRight), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CutBottomRightProperty = DependencyProperty.Register(
        nameof(CutBottomRight), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CutBottomLeftProperty = DependencyProperty.Register(
        nameof(CutBottomLeft), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // SC-Radio: resplandor barato. Sustituye al DropShadowEffect: con AllowsTransparency WPF dibuja los efectos
    // por software y los rehace en cada cambio de tamano/posicion, lo que volvia lento mover y redimensionar el panel.
    // Aqui son tres trazos anchos y semitransparentes (alfa del pincel = alfa de cada pasada) detras del relleno.
    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(
        nameof(Glow), typeof(Brush), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlowRadiusProperty = DependencyProperty.Register(
        nameof(GlowRadius), typeof(double), typeof(ScRadioChamfer),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Glow { get => (Brush)GetValue(GlowProperty); set => SetValue(GlowProperty, value); }
    public double GlowRadius { get => (double)GetValue(GlowRadiusProperty); set => SetValue(GlowRadiusProperty, value); }

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double CutTopLeft { get => (double)GetValue(CutTopLeftProperty); set => SetValue(CutTopLeftProperty, value); }
    public double CutTopRight { get => (double)GetValue(CutTopRightProperty); set => SetValue(CutTopRightProperty, value); }
    public double CutBottomRight { get => (double)GetValue(CutBottomRightProperty); set => SetValue(CutBottomRightProperty, value); }
    public double CutBottomLeft { get => (double)GetValue(CutBottomLeftProperty); set => SetValue(CutBottomLeftProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var t = Stroke == null ? 0 : StrokeThickness;
        var h = t / 2;
        var w = ActualWidth;
        var ht = ActualHeight;
        if (w <= t || ht <= t) return;

        var max = Math.Min(w, ht) / 2;
        var tl = Math.Min(CutTopLeft, max);
        var tr = Math.Min(CutTopRight, max);
        var br = Math.Min(CutBottomRight, max);
        var bl = Math.Min(CutBottomLeft, max);

        // La geometria solo se recalcula si cambia el tamano o los chaflanes (no al cambiar de pincel por hover)
        var key = (w, ht, t, tl, tr, br, bl);
        if (_geometry == null || _geometryKey != key)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(h + tl, h), true, true);
                ctx.LineTo(new Point(w - h - tr, h), true, false);
                if (tr > 0) ctx.LineTo(new Point(w - h, h + tr), true, false);
                ctx.LineTo(new Point(w - h, ht - h - br), true, false);
                if (br > 0) ctx.LineTo(new Point(w - h - br, ht - h), true, false);
                ctx.LineTo(new Point(h + bl, ht - h), true, false);
                if (bl > 0) ctx.LineTo(new Point(h, ht - h - bl), true, false);
                ctx.LineTo(new Point(h, h + tl), true, false);
            }

            geometry.Freeze();
            _geometry = geometry;
            _geometryKey = key;
        }

        // Resplandor antes del relleno, como la sombra a la que sustituye (lo que tapa un relleno opaco no se ve).
        // Tres pasadas cada vez mas anchas: mas intensidad cerca del trazo, como un desenfoque.
        if (Glow != null && GlowRadius > 0)
        {
            const int passes = 3;
            for (var i = passes; i >= 1; i--)
            {
                var glowPen = new Pen(Glow, Math.Max(t, 1) + 2 * GlowRadius * i / passes) { LineJoin = PenLineJoin.Round };
                if (glowPen.CanFreeze) glowPen.Freeze();
                dc.DrawGeometry(null, glowPen, _geometry);
            }
        }

        Pen pen = null;
        if (t > 0)
        {
            pen = new Pen(Stroke, t);
            if (pen.CanFreeze) pen.Freeze();
        }

        dc.DrawGeometry(Fill, pen, _geometry);
    }

    private StreamGeometry _geometry;
    private (double w, double h, double t, double tl, double tr, double br, double bl) _geometryKey;
}

// Pasa a MAYUSCULAS el texto enlazado (nombres de canal en el desplegable de canales).
public class ScRadioUpperConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.ToString()?.ToUpperInvariant();
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

// Propiedades adjuntas del tema. El code-behind de upstream pinta colores por codigo (verde LCD #00FF00
// en la frecuencia, Colors.Green/DarkBlue/Red en los LED) y un valor local gana siempre a un estilo;
// estas propiedades vigilan el cambio y lo sustituyen por el color del tema sin editar ese C#.
public static class ScRadioMfd
{
    private static readonly Color LcdGreen = Color.FromRgb(0x00, 0xFF, 0x00);
    private static readonly Color LcdCyan = Color.FromRgb(0x5C, 0xF2, 0xFF);

    // Fondo de los displays: negro con un halo cian muy tenue en el centro (opaco, sin transparencia ni efectos).
    private static readonly Brush LcdHalo = CreateLcdHalo();

    private static Brush CreateLcdHalo()
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.55,
            RadiusY = 0.9
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x0A, 0x2E, 0x34), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x05, 0x16, 0x1A), 0.55));
        brush.GradientStops.Add(new GradientStop(Colors.Black, 1));
        brush.Freeze();
        return brush;
    }

    // Colores de LED que pinta upstream -> version mas luminosa para fondo oscuro.
    private static readonly Dictionary<Color, Color> LedMap = new()
    {
        { Colors.Green, Color.FromRgb(0x2B, 0xE0, 0x6B) },     // radio seleccionada
        { Colors.DarkBlue, Color.FromRgb(0x4F, 0x86, 0xFF) },  // transmision simultanea
        { Colors.Red, Color.FromRgb(0xFF, 0x3B, 0x3B) },       // sin radio / no conectado
        { Colors.Orange, Color.FromRgb(0xFF, 0xB0, 0x20) }     // radio libre (ambar)
    };

    public static readonly DependencyProperty LcdTextProperty = DependencyProperty.RegisterAttached(
        "LcdText", typeof(bool), typeof(ScRadioMfd), new PropertyMetadata(false, OnLcdTextChanged));

    public static readonly DependencyProperty LedProperty = DependencyProperty.RegisterAttached(
        "Led", typeof(bool), typeof(ScRadioMfd), new PropertyMetadata(false, OnLedChanged));

    public static readonly DependencyProperty UpperCaseProperty = DependencyProperty.RegisterAttached(
        "UpperCase", typeof(bool), typeof(ScRadioMfd), new PropertyMetadata(false, OnUpperCaseChanged));

    // Flecha que dibuja la plantilla de ScMfd.Button sobre el boton (null = ninguna). La usan ScMfd.ArrowUpButton / ArrowDownButton.
    public static readonly DependencyProperty ArrowProperty = DependencyProperty.RegisterAttached(
        "Arrow", typeof(Geometry), typeof(ScRadioMfd), new PropertyMetadata(null));

    public static Geometry GetArrow(DependencyObject d) => (Geometry)d.GetValue(ArrowProperty);
    public static void SetArrow(DependencyObject d, Geometry value) => d.SetValue(ArrowProperty, value);
    public static bool GetLcdText(DependencyObject d) => (bool)d.GetValue(LcdTextProperty);
    public static void SetLcdText(DependencyObject d, bool value) => d.SetValue(LcdTextProperty, value);
    public static bool GetLed(DependencyObject d) => (bool)d.GetValue(LedProperty);
    public static void SetLed(DependencyObject d, bool value) => d.SetValue(LedProperty, value);
    public static bool GetUpperCase(DependencyObject d) => (bool)d.GetValue(UpperCaseProperty);
    public static void SetUpperCase(DependencyObject d, bool value) => d.SetValue(UpperCaseProperty, value);

    // El panel AWACS se repinta entero cada 80 ms. Asignar un pincel nuevo obliga a dibujar aunque sea del mismo color, y
    // reasignar un texto deshace las mayusculas del tema: con todo quieto eran 10 dibujos por segundo. Paint y Write solo asignan
    // si el control no ensena ya lo pedido (tal cual, o convertido por el tema). No se recuerda nada aparte: si algo cambia el
    // control por otro camino, la vuelta siguiente lo corrige.
    public static void Paint(DependencyObject d, DependencyProperty property, Color asked)
    {
        // Sin valor propio se asigna aunque el color coincida: si no, un estilo (boton desactivado...) podria cambiarlo despues
        if (d.ReadLocalValue(property) != DependencyProperty.UnsetValue
            && d.GetValue(property) is SolidColorBrush { Color: var shown }
            && (shown == asked || shown == Themed(d, property, asked))) return;

        var brush = new SolidColorBrush(asked);
        brush.Freeze();
        d.SetValue(property, brush);
    }

    public static void Write(TextBlock block, string asked)
    {
        var shown = block.Text;
        if (shown == asked || (GetUpperCase(block) && shown == asked?.ToUpperInvariant())) return;
        block.Text = asked;
    }

    // El color en que el tema convierte el pedido (el mismo si no lo toca)
    private static Color Themed(DependencyObject d, DependencyProperty property, Color asked)
    {
        if (property == Shape.FillProperty) return GetLed(d) && LedMap.TryGetValue(asked, out var led) ? led : asked;
        return GetLcdText(d) && asked == LcdGreen ? LcdCyan : asked;
    }

    // El cambio se aplica fuera de la notificacion en curso: WPF no admite sustituir un Freezable
    // (pincel) mientras esta invalidando el mismo valor. Prioridad Send: antes de que se dibuje el siguiente cuadro.
    private static void Defer(DependencyObject d, Action action)
    {
        d.Dispatcher.BeginInvoke(DispatcherPriority.Send, action);
    }

    private static void OnLcdTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue) return;
        DependencyProperty foreground;
        if (d is TextBlock) foreground = TextBlock.ForegroundProperty;
        else if (d is Control) foreground = Control.ForegroundProperty;
        else return;

        var background = d is TextBlock ? TextBlock.BackgroundProperty : Control.BackgroundProperty;

        bool NeedsRemap() => d.GetValue(foreground) is SolidColorBrush { Color: var c } && c == LcdGreen;

        // SC-Radio: el halo del texto es un degradado radial opaco en el fondo (negro -> cian muy tenue), no un
        // DropShadowEffect: cada efecto se calcula por software con la ventana transparente y hacia el panel lento.
        bool NeedsHalo() => d.GetValue(background) is SolidColorBrush { Color: var b } && b == Colors.Black;

        void Apply()
        {
            if (NeedsRemap())
            {
                var brush = new SolidColorBrush(LcdCyan);
                brush.Freeze();
                d.SetCurrentValue(foreground, brush);
            }

            if (NeedsHalo()) d.SetCurrentValue(background, LcdHalo);
        }

        void OnChanged(object s, EventArgs a)
        {
            if (NeedsRemap() || NeedsHalo()) Defer(d, Apply);
        }

        DependencyPropertyDescriptor.FromProperty(foreground, d.GetType()).AddValueChanged(d, OnChanged);
        DependencyPropertyDescriptor.FromProperty(background, d.GetType()).AddValueChanged(d, OnChanged);
        OnChanged(d, null);
    }

    private static void OnLedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue || d is not Shape shape) return;

        bool NeedsRemap() => shape.Fill is SolidColorBrush { Color: var c } && LedMap.ContainsKey(c);

        // SC-Radio: el brillo del LED es un aro translucido de su mismo color (el trazo), no un DropShadowEffect:
        // con ventana transparente cada efecto se calcula por software en cada cambio de tamano/posicion.
        Color? WantedHalo()
        {
            if (shape.Fill is not SolidColorBrush { Color: var c }) return null;
            if (LedMap.TryGetValue(c, out var mapped)) c = mapped;
            c.A = 0x66;
            return c;
        }

        bool NeedsHalo() => WantedHalo() is { } wanted && !(shape.Stroke is SolidColorBrush { Color: var s } && s == wanted);

        void Apply()
        {
            if (NeedsRemap())
            {
                var brush = new SolidColorBrush(LedMap[((SolidColorBrush)shape.Fill).Color]);
                brush.Freeze();
                shape.SetCurrentValue(Shape.FillProperty, brush);
            }

            if (WantedHalo() is { } halo && NeedsHalo())
            {
                var stroke = new SolidColorBrush(halo);
                stroke.Freeze();
                shape.SetCurrentValue(Shape.StrokeProperty, stroke);
                shape.SetCurrentValue(Shape.StrokeThicknessProperty, 3.0);
            }
        }

        void OnChanged(object s, EventArgs a)
        {
            if (NeedsRemap() || NeedsHalo()) Defer(shape, Apply);
        }

        DependencyPropertyDescriptor.FromProperty(Shape.FillProperty, d.GetType()).AddValueChanged(d, OnChanged);
        OnChanged(d, null);
    }

    private static void OnUpperCaseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue || d is not TextBlock tb) return;

        bool NeedsUpper() => tb.Text != null && tb.Text != tb.Text.ToUpperInvariant();

        // SetCurrentValue conserva el enlace de datos (si lo hay) y el valor local del code-behind
        void Apply()
        {
            if (NeedsUpper()) tb.SetCurrentValue(TextBlock.TextProperty, tb.Text.ToUpperInvariant());
        }

        void OnChanged(object s, EventArgs a)
        {
            if (NeedsUpper()) Defer(tb, Apply);
        }

        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, d.GetType()).AddValueChanged(d, OnChanged);
        OnChanged(d, null);
    }
}
