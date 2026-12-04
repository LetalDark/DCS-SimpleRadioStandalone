namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: silencio de una radio del panel AWACS (puro, sin WPF). Pulsar el altavoz silencia la radio sin tocar la barra: el
// volumen que dejo el usuario se conserva y vuelve al quitar el silencio. Mover la barra quita el silencio. El estado vive en
// la radio (volumen y silencio); lo que suena es el volumen efectivo.
public static class ScRadioMute
{
    /// <summary>Volumen al que sube una radio al 0 % cuando se pulsa su altavoz (100 %).</summary>
    public const float FullVolume = 1.0f;

    /// <summary>Opacidad de la barra mientras la radio esta silenciada (la misma que una barra desactivada).</summary>
    public const double MutedBarOpacity = 0.4;

    /// <summary>Volumen con el que suena la radio: 0 si esta silenciada, el de la barra si no.</summary>
    public static float Effective(float volume, bool muted) => muted ? 0f : volume;

    /// <summary>
    ///     Efecto de pulsar el altavoz: silenciada, quita el silencio y devuelve el volumen de la barra; sin silenciar, la
    ///     silencia y la barra no se mueve. Con la barra al 0 % no hay nada que silenciar ni que devolver, asi que sube al 100 %.
    /// </summary>
    public static (float Volume, bool Muted) Toggle(float volume, bool muted)
    {
        if (ScRadioVolumeDisplay.FromVolume(volume) <= 0) return (FullVolume, false);
        return (volume, !muted);
    }

    /// <summary>Efecto de mover la barra (arrastrar, pulsar en un punto, teclado o atajo): el nuevo volumen y sin silencio.</summary>
    public static (float Volume, bool Muted) MoveBar(float newVolume)
    {
        var clamped = float.IsNaN(newVolume) ? 0f : System.Math.Clamp(newVolume, 0f, 1f);
        return (clamped, false);
    }

    /// <summary>Porcentaje que ensena el panel: 0 si esta silenciada, el de la barra si no.</summary>
    public static int Percent(double sliderValue, bool muted) =>
        muted ? 0 : ScRadioVolumeDisplay.ToPercent(sliderValue);
}
