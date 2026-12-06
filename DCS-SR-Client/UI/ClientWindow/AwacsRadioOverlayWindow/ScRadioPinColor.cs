using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: indicador de "Fijar radio": la etiqueta con el nombre de la radio fijada cambia de color (solo color, nada mas).
// El color (amarillo dorado) esta en Themes/ScMfd.xaml, clave ScMfd.PinnedBrush; el normal es el #E7E7E7 de siempre.
// Cuando una seleccion se rechaza por la fijada, la misma etiqueta parpadea (Blink): fondo amarillo y texto oscuro, y vuelve.
internal static class ScRadioPinColor
{
    private static readonly Brush NormalBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE7, 0xE7, 0xE7)));
    private static readonly Brush FallbackPinnedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xE1, 0x4D)));
    private static readonly Brush FallbackDarkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x05, 0x09, 0x0C)));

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

    /// <summary>
    ///     Aviso de seleccion rechazada: el fondo de la etiqueta pasa al amarillo de la fijada con el texto oscuro y vuelve, dos
    ///     veces en ~0,9 s (calendario en <see cref="ScRadioPinBlink" />). Es una animacion sobre el fondo y el texto: no toca
    ///     el valor local ni el tamano de la etiqueta, y al acabar queda como estaba. Otro aviso mientras corre la reinicia.
    /// </summary>
    public static void Blink(TextBlock label)
    {
        var yellow = label.TryFindResource("ScMfd.PinnedBrush") as Brush ?? FallbackPinnedBrush;
        var dark = label.TryFindResource("ScMfd.BackgroundBrush") as Brush ?? FallbackDarkBrush;

        label.BeginAnimation(TextBlock.BackgroundProperty, Animation(label, TextBlock.BackgroundProperty, yellow));
        label.BeginAnimation(TextBlock.ForegroundProperty, Animation(label, TextBlock.ForegroundProperty, dark));
    }

    private static ObjectAnimationUsingKeyFrames Animation(TextBlock label, DependencyProperty property, Brush onBrush)
    {
        // el valor de "apagado" es el de siempre (el que tendria sin animacion)
        var offBrush = label.GetAnimationBaseValue(property) as Brush;

        var animation = new ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(ScRadioPinBlink.TotalMs),
            FillBehavior = FillBehavior.Stop
        };

        foreach (var (ms, on) in ScRadioPinBlink.Steps())
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(on ? onBrush : offBrush, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));

        return animation;
    }
}
