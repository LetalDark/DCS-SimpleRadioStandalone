using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SharpDX.DirectInput;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: nombre de tecla para la pestana Controls.
// El binding de teclado guarda (Button) el INDICE dentro de KeyboardState.AllKeys, no el codigo DirectInput
// ni un WPF Key. Aqui se pasa indice -> tecla DirectInput (codigo = scancode, +0x80 si es extendida)
// -> nombre que Windows da a ese scancode en la distribucion de teclado activa (GetKeyNameText).
// Solo cambia lo que se muestra; el formato guardado no se toca.
public static class ScRadioKeyNames
{
    private static readonly Lazy<HashSet<Guid>> KeyboardInstances = new(() =>
    {
        try
        {
            using var di = new DirectInput();
            return di.GetDevices(DeviceClass.Keyboard, DeviceEnumerationFlags.AllDevices)
                .Select(d => d.InstanceGuid).ToHashSet();
        }
        catch
        {
            return new HashSet<Guid>();
        }
    });

    // SC-Radio: ratones (DirectInput). Su producto sale como "Mouse" aunque el teclado salga traducido ("Teclado"):
    // por eso se identifican por instancia y no por nombre.
    private static readonly Lazy<HashSet<Guid>> MouseInstances = new(() =>
    {
        try
        {
            using var di = new DirectInput();
            return di.GetDevices(DeviceClass.Pointer, DeviceEnumerationFlags.AllDevices)
                .Where(d => d.Type == DeviceType.Mouse).Select(d => d.InstanceGuid).ToHashSet();
        }
        catch
        {
            return new HashSet<Guid>();
        }
    });

    // Teclas extendidas reales (prefijo E0): codigo DirectInput = 0x80 | scancode.
    // El resto de codigos >= 0x80 (multimedia, web, Kana...) no son scancodes y se muestran con el nombre del enum.
    private static readonly HashSet<Key> ExtendedKeys = new()
    {
        Key.NumberPadEnter, Key.RightControl, Key.Divide, Key.PrintScreen, Key.RightAlt, Key.Pause,
        Key.Home, Key.Up, Key.PageUp, Key.Left, Key.Right, Key.End, Key.Down, Key.PageDown,
        Key.Insert, Key.Delete, Key.LeftWindowsKey, Key.RightWindowsKey, Key.Applications
    };

    private static readonly Lazy<List<Key>> AllKeys = new(() => new KeyboardState().AllKeys.ToList());

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int lParam, StringBuilder name, int size);

    public static bool IsMouse(string deviceName, Guid instanceGuid)
    {
        return MouseInstances.Value.Contains(instanceGuid) ||
               (deviceName ?? "").Trim().ToLowerInvariant() == "mouse";
    }

    // SC-Radio: el boton de raton se guarda como indice DirectInput (0 izquierdo, 1 derecho, 2 central, 3 y 4 laterales)
    // y se muestra 1-based como en Windows (el 1, izquierdo, nunca se puede asignar). "Boton 5" no se confunde con la tecla 5.
    public static string MouseButtonText(int button)
    {
        return Properties.ScRadio.MouseButton(button + 1);
    }

    // SC-Radio: el mando Xbox (XInput) se identifica por su GUID fijo o por su nombre
    public static bool IsXbox(string deviceName, Guid instanceGuid)
    {
        return instanceGuid == Input.XInputController.DeviceGuid || deviceName == "XInputController";
    }

    // SC-Radio: el nombre del producto va traducido ("Teclado"), por eso no basta comparar con "keyboard".
    public static bool IsKeyboard(string deviceName, Guid instanceGuid)
    {
        return KeyboardInstances.Value.Contains(instanceGuid) ||
               (deviceName ?? "").Trim().ToLowerInvariant() == "keyboard";
    }

    // null si el dispositivo no es un teclado (el llamador sigue con su logica de siempre)
    public static string TryGetName(int index, string deviceName, Guid instanceGuid)
    {
        if (!IsKeyboard(deviceName, instanceGuid)) return null;

        var keys = AllKeys.Value;
        if (index < 0 || index >= keys.Count) return null;

        var key = keys[index];

        // SC-Radio: Ctrl, Alt y Mayus con nombre corto y en castellano (Windows los da como "CTRL", "MAYUSCULAS"...)
        switch (key)
        {
            case Key.LeftControl: return Properties.ScRadio.KeyCtrl;
            case Key.RightControl: return Properties.ScRadio.KeyCtrlRight;
            case Key.LeftAlt: return Properties.ScRadio.KeyAlt;
            case Key.RightAlt: return Properties.ScRadio.KeyAltGr;
            case Key.LeftShift: return Properties.ScRadio.KeyShift;
            case Key.RightShift: return Properties.ScRadio.KeyShiftRight;
        }

        var code = (int)key;
        if (code > (int)Key.F15 && !ExtendedKeys.Contains(key)) return key.ToString();
        var scan = code & 0x7F;
        var extended = (code & 0x80) != 0;

        // GetKeyNameText confunde estos dos: NumLock (0x45) necesita el bit extendido y Pause (0xC5) no.
        if (key == Key.NumberLock) extended = true;
        else if (key == Key.Pause) extended = false;

        var sb = new StringBuilder(64);
        var len = GetKeyNameText((scan << 16) | (extended ? 1 << 24 : 0), sb, sb.Capacity);
        return len > 0 ? sb.ToString() : key.ToString();
    }
}
