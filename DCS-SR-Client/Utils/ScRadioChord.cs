using System;
using System.Collections.Generic;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: atajos de la pestana Controles con combinacion ("Alt + 1") en una sola fila.
// Por dentro se guarda igual que siempre: la accion es el binding `X` y lo que se mantiene pulsado es el binding
// `Modifier X` (X + 100). Asi nadie pierde los atajos ya asignados. Sin WPF ni DirectInput: se prueba en
// DCS-SR-CommonTests (que incluye este archivo con <Compile Include>).

// Una entrada pulsada en este momento (tecla, boton de raton o joystick, seta fuera del centro, boton Xbox).
// ModifierLike: Ctrl, Mays o Alt; si dos entradas llegan en el mismo sondeo, estas van primero.
public sealed class ScRadioPressedInput
{
    public InputDevice Input { get; init; }
    public bool ModifierLike { get; init; }
}

// Captura de un atajo: se llama a Update con lo que esta pulsado en cada sondeo.
//  - Lo que ya estaba pulsado al empezar (el clic en "Asignar", una tecla atascada) no cuenta hasta que se suelta.
//  - Se anotan las entradas en el orden en que se pulsan, como mucho dos: "Alt + 1" es mantener Alt y pulsar 1.
//  - Se acaba cuando se suelta todo: lo anotado es el atajo (una entrada o dos). Una tercera entrada se ignora.
public sealed class ScRadioChordCapture
{
    public const int MaxInputs = 2;

    private readonly List<InputDevice> _chord = new();
    private readonly HashSet<(Guid, int)> _heldAtStart;

    public ScRadioChordCapture(IEnumerable<ScRadioPressedInput> heldAtStart)
    {
        _heldAtStart = heldAtStart.Select(p => Key(p.Input)).ToHashSet();
    }

    // En el orden en que se pulsaron (el primero es lo que se mantiene, el ultimo la accion)
    public IReadOnlyList<InputDevice> Result => _chord;

    public bool IsDone { get; private set; }

    private static (Guid, int) Key(InputDevice input)
    {
        return (input.InstanceGuid, input.Button);
    }

    // true cuando el atajo esta completo (se solto todo)
    public bool Update(IReadOnlyList<ScRadioPressedInput> pressedNow)
    {
        if (IsDone) return true;

        var now = pressedNow.Select(p => Key(p.Input)).ToHashSet();
        _heldAtStart.RemoveWhere(k => !now.Contains(k));

        var fresh = pressedNow.Where(p => !_heldAtStart.Contains(Key(p.Input))).ToList();

        // OrderBy es estable: dentro del mismo sondeo, primero Ctrl/Mays/Alt y luego el orden de lectura
        foreach (var p in fresh.Where(p => !_chord.Any(c => Key(c) == Key(p.Input)))
                     .OrderByDescending(p => p.ModifierLike))
            if (_chord.Count < MaxInputs)
                _chord.Add(p.Input);

        if (_chord.Count > 0 && fresh.Count == 0) IsDone = true;
        return IsDone;
    }
}

// Que binding guardar y como leer los ya guardados
public sealed class ScRadioChordPlan
{
    public InputDevice Main { get; init; }

    // null si el atajo es una sola entrada: hay que borrar el modificador que hubiera
    public InputDevice Modifier { get; init; }
}

public static class ScRadioChord
{
    public const string Separator = " + ";

    // El binding de modificador de una accion (la convencion de SRS: el de la accion + 100)
    public static InputBinding ModifierOf(InputBinding main)
    {
        return (InputBinding)((int)main + 100);
    }

    // Una entrada: la accion. Dos: la ultima pulsada es la accion y la primera el modificador (lo que se mantiene).
    public static ScRadioChordPlan Plan(InputBinding main, IReadOnlyList<InputDevice> chord)
    {
        if (chord == null || chord.Count == 0) throw new ArgumentException("Atajo vacio", nameof(chord));

        var action = chord[chord.Count - 1];
        var modifier = chord.Count > 1 ? chord[chord.Count - 2] : null;
        return new ScRadioChordPlan
        {
            Main = Copy(action, main),
            Modifier = modifier == null ? null : Copy(modifier, ModifierOf(main))
        };
    }

    // Los bindings guardados de una accion, en el orden en que se muestran y se pulsan: el modificador primero.
    // Un modificador sin accion no hace nada (el sondeo lo ignora): se muestra como "sin asignar".
    public static List<InputDevice> FromProfile(IReadOnlyDictionary<InputBinding, InputDevice> profile,
        InputBinding main)
    {
        var result = new List<InputDevice>();
        if (profile == null || !profile.TryGetValue(main, out var action) || action == null) return result;

        if (profile.TryGetValue(ModifierOf(main), out var modifier) && modifier != null) result.Add(modifier);
        result.Add(action);
        return result;
    }

    // "Alt + 1"
    public static string JoinButtons(IEnumerable<string> buttonTexts)
    {
        return string.Join(Separator, buttonTexts);
    }

    // "Teclado" si es el mismo dispositivo, "Joystick + Teclado" si son distintos (por instancia, no por nombre:
    // dos joysticks iguales salen dos veces)
    public static string JoinDevices(IEnumerable<(Guid Guid, string Name)> devices)
    {
        var seen = new HashSet<Guid>();
        return string.Join(Separator, devices.Where(d => seen.Add(d.Guid)).Select(d => d.Name));
    }

    private static InputDevice Copy(InputDevice source, InputBinding bind)
    {
        return new InputDevice
        {
            InputBind = bind,
            DeviceName = source.DeviceName,
            Button = source.Button,
            InstanceGuid = source.InstanceGuid,
            ButtonValue = source.ButtonValue
        };
    }
}
