using System.Globalization;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: textos de la pestana Controls para joysticks, setas (POV) y mandos Xbox (XInput).
// Solo cambia lo que se muestra: el perfil (Button/ButtonValue) y los bindings guardados no se tocan.
// Sin WPF ni DirectInput ni recursos: los textos llegan en ScRadioInputLabels, para poder probarlo en
// DCS-SR-CommonTests (que incluye este archivo con <Compile Include>).
//
// Como se guarda cada caso (InputDeviceManager.AssignButton):
//  - Joystick: Button = indice de boton (0-127), ButtonValue = 1.
//  - Seta: Button = 128 + n (n = 0..3), ButtonValue = angulo en centesimas de grado (0 = arriba, 9000 = derecha,
//    18000 = abajo, 27000 = izquierda; 4500, 13500, 22500 y 31500 las diagonales). -1 (o 65535) = centrada.
//  - Xbox (XInputController): Button = valor de la mascara GamepadButtonFlags, ButtonValue = 0/1.
public sealed class ScRadioInputLabels
{
    public string Button { get; init; } = "Button {0}";
    public string Pov { get; init; } = "POV {0} {1}";
    public string Dpad { get; init; } = "D-pad {0}";
    public string Up { get; init; } = "up";
    public string Down { get; init; } = "down";
    public string Left { get; init; } = "left";
    public string Right { get; init; } = "right";
    public string Centre { get; init; } = "centre";
    public string StickLeft { get; init; } = "Left stick";
    public string StickRight { get; init; } = "Right stick";
    public string Back { get; init; } = "Back";
    public string Start { get; init; } = "Start";
}

public static class ScRadioInputNames
{
    // Mascaras de SharpDX.XInput.GamepadButtonFlags (las de XINPUT_GAMEPAD_*). Se repiten aqui para no depender de SharpDX.
    private const int DPadUp = 0x0001;
    private const int DPadDown = 0x0002;
    private const int DPadLeft = 0x0004;
    private const int DPadRight = 0x0008;
    private const int Start = 0x0010;
    private const int Back = 0x0020;
    private const int LeftThumb = 0x0040;
    private const int RightThumb = 0x0080;
    private const int LeftShoulder = 0x0100;
    private const int RightShoulder = 0x0200;
    private const int A = 0x1000;
    private const int B = 0x2000;
    private const int X = 0x4000;
    private const int Y = 0x8000;

    // Texto de un boton que no es de teclado ni de raton: joystick (boton o seta) o mando Xbox.
    public static string Describe(int button, int buttonValue, bool isXInput, ScRadioInputLabels labels)
    {
        if (isXInput) return XInputButton(button, labels);
        return button < 128 ? JoystickButton(button, labels) : Pov(button, buttonValue, labels);
    }

    // "Boton 5": el indice guardado es 0-based, se muestra 1-based como en el panel de dispositivos de Windows.
    public static string JoystickButton(int button, ScRadioInputLabels labels)
    {
        return string.Format(CultureInfo.CurrentCulture, labels.Button, button + 1);
    }

    // "POV 1 arriba", "POV 1 arriba dcha." (diagonal), "POV 1 centro" (soltada).
    // Un angulo que no es multiplo de 45 grados (algunos drivers) se muestra en grados: "POV 1 20°".
    public static string Pov(int button, int buttonValue, ScRadioInputLabels labels)
    {
        return string.Format(CultureInfo.CurrentCulture, labels.Pov, button - 127, PovDirection(buttonValue, labels));
    }

    private static string PovDirection(int value, ScRadioInputLabels labels)
    {
        // DirectInput: -1 (0xFFFFFFFF) = centrada; algunos drivers dan 65535.
        if (value < 0 || value >= 36000) return labels.Centre;

        if (value % 4500 != 0)
        {
            var degrees = value / 100.0;
            return degrees.ToString("0.##", CultureInfo.InvariantCulture) + "°";
        }

        return (value / 4500) switch
        {
            0 => labels.Up,
            1 => labels.Up + " " + labels.Right,
            2 => labels.Right,
            3 => labels.Down + " " + labels.Right,
            4 => labels.Down,
            5 => labels.Down + " " + labels.Left,
            6 => labels.Left,
            _ => labels.Up + " " + labels.Left
        };
    }

    // Nombre del boton de un mando Xbox a partir de su mascara. Una mascara que no se conoce (p. ej. el boton Guia,
    // que XInput normal no da, o una combinacion) se muestra en hexadecimal, como dato y no como un "boton N" falso.
    public static string XInputButton(int mask, ScRadioInputLabels labels)
    {
        return mask switch
        {
            A => "A",
            B => "B",
            X => "X",
            Y => "Y",
            LeftShoulder => "LB",
            RightShoulder => "RB",
            Back => labels.Back,
            Start => labels.Start,
            LeftThumb => labels.StickLeft,
            RightThumb => labels.StickRight,
            DPadUp => string.Format(CultureInfo.CurrentCulture, labels.Dpad, labels.Up),
            DPadDown => string.Format(CultureInfo.CurrentCulture, labels.Dpad, labels.Down),
            DPadLeft => string.Format(CultureInfo.CurrentCulture, labels.Dpad, labels.Left),
            DPadRight => string.Format(CultureInfo.CurrentCulture, labels.Dpad, labels.Right),
            _ => "0x" + mask.ToString("X4", CultureInfo.InvariantCulture)
        };
    }
}
