using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
        dc.DrawGeometry(Fill, t > 0 ? new Pen(Stroke, t) : null, geometry);
    }
}

// Convierte el relleno de un indicador (Ellipse) en un resplandor de su mismo color:
// los LED verde/ambar/rojo que pinta el code-behind brillan sin tocar la logica.
public class ScRadioGlowConverter : IValueConverter
{
    private static readonly Dictionary<Color, DropShadowEffect> Cache = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SolidColorBrush brush) return null;
        lock (Cache)
        {
            if (!Cache.TryGetValue(brush.Color, out var effect))
            {
                effect = new DropShadowEffect
                {
                    Color = brush.Color,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.9
                };
                effect.Freeze();
                Cache[brush.Color] = effect;
            }

            return effect;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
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

    public static bool GetLcdText(DependencyObject d) => (bool)d.GetValue(LcdTextProperty);
    public static void SetLcdText(DependencyObject d, bool value) => d.SetValue(LcdTextProperty, value);
    public static bool GetLed(DependencyObject d) => (bool)d.GetValue(LedProperty);
    public static void SetLed(DependencyObject d, bool value) => d.SetValue(LedProperty, value);
    public static bool GetUpperCase(DependencyObject d) => (bool)d.GetValue(UpperCaseProperty);
    public static void SetUpperCase(DependencyObject d, bool value) => d.SetValue(UpperCaseProperty, value);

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

        bool NeedsRemap() => d.GetValue(foreground) is SolidColorBrush { Color: var c } && c == LcdGreen;

        void Apply()
        {
            if (!NeedsRemap()) return;
            var brush = new SolidColorBrush(LcdCyan);
            brush.Freeze();
            d.SetCurrentValue(foreground, brush);
        }

        void OnChanged(object s, EventArgs a)
        {
            if (NeedsRemap()) Defer(d, Apply);
        }

        DependencyPropertyDescriptor.FromProperty(foreground, d.GetType()).AddValueChanged(d, OnChanged);
        OnChanged(d, null);
    }

    private static void OnLedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue || d is not Shape shape) return;

        bool NeedsRemap() => shape.Fill is SolidColorBrush { Color: var c } && LedMap.ContainsKey(c);

        void Apply()
        {
            if (!NeedsRemap()) return;
            var brush = new SolidColorBrush(LedMap[((SolidColorBrush)shape.Fill).Color]);
            brush.Freeze();
            shape.SetCurrentValue(Shape.FillProperty, brush);
        }

        void OnChanged(object s, EventArgs a)
        {
            if (NeedsRemap()) Defer(shape, Apply);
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
