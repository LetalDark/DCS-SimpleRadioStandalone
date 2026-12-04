using System;
using System.Globalization;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

public enum ScRadioVolumeIcon
{
    /// <summary>0 %: altavoz tachado.</summary>
    Muted,

    /// <summary>De 1 % a 49 %: altavoz con una onda.</summary>
    Low,

    /// <summary>50 % o mas: altavoz con todas las ondas.</summary>
    High
}

// SC-Radio: como se enseña el volumen de cada radio del panel AWACS (puro, sin WPF): el porcentaje entero que va a la derecha
// de la barra ("90%") y el icono de altavoz de su izquierda, que cambia con el nivel.
public static class ScRadioVolumeDisplay
{
    /// <summary>Primer porcentaje que cuenta como volumen "alto" (por debajo, "bajo"; 0 es tachado).</summary>
    public const int HighFrom = 50;

    // Segoe MDL2 Assets: Mute (altavoz con raya), Volume1 (una onda) y Volume3 (todas las ondas).
    public const string MutedGlyph = "";
    public const string LowGlyph = "";
    public const string HighGlyph = "";

    /// <summary>Porcentaje entero (0..100) del valor del control de volumen (0..100), redondeado como lo ve el usuario.</summary>
    public static int ToPercent(double sliderValue)
    {
        if (double.IsNaN(sliderValue)) return 0;
        return (int)Math.Round(Math.Clamp(sliderValue, 0, 100), MidpointRounding.AwayFromZero);
    }

    /// <summary>Porcentaje entero del volumen de la radio (0..1; el control lo enseña como volumen * 100).</summary>
    public static int FromVolume(double volume) => ToPercent(volume * 100.0);

    public static ScRadioVolumeIcon IconFor(int percent)
    {
        if (percent <= 0) return ScRadioVolumeIcon.Muted;
        return percent < HighFrom ? ScRadioVolumeIcon.Low : ScRadioVolumeIcon.High;
    }

    public static string GlyphFor(ScRadioVolumeIcon icon) => icon switch
    {
        ScRadioVolumeIcon.Muted => MutedGlyph,
        ScRadioVolumeIcon.Low => LowGlyph,
        _ => HighGlyph
    };

    /// <summary>"90%".</summary>
    public static string PercentText(int percent) => percent.ToString(CultureInfo.InvariantCulture) + "%";
}
