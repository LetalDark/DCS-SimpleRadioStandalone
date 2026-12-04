namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: logica pura del selector numerico del intercom del panel AWACS (flechas izquierda/derecha sobre un display):
// limites, paso y que flechas se apagan. Sin WPF, para probarla.
public static class ScRadioStepper
{
    /// <summary>Menor numero de intercom (el selector de upstream era 1-30).</summary>
    public const int IntercomMin = 1;

    /// <summary>Mayor numero de intercom.</summary>
    public const int IntercomMax = 30;

    /// <summary>Deja el valor dentro de [min, max].</summary>
    public static int Clamp(int value, int min, int max)
    {
        return value < min ? min : value > max ? max : value;
    }

    /// <summary>Valor tras un paso de <paramref name="delta" />, sin salirse de [min, max] (no da la vuelta).</summary>
    public static int Step(int value, int delta, int min, int max)
    {
        return Clamp(value + delta, min, max);
    }

    /// <summary>La flecha de la izquierda esta activa si hay algo por debajo.</summary>
    public static bool CanDecrease(int value, int min)
    {
        return value > min;
    }

    /// <summary>La flecha de la derecha esta activa si hay algo por encima.</summary>
    public static bool CanIncrease(int value, int max)
    {
        return value < max;
    }
}
