using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;
using SharpDX.DirectInput;
using SharpDX.XInput;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;

// SC-Radio: captura de un atajo con combinacion para la pestana Controles (ver Utils/ScRadioChord.cs).
// AssignButton (upstream) sigue como estaba; esto lo sustituye solo en la pestana Controles.
public partial class InputDeviceManager
{
    /// <summary>
    ///     El panel AWACS esta pidiendo que se escriba en un campo (la clave de cifrado): el teclado no cuenta para los atajos
    ///     ni el PTT (los ratones y mandos siguen igual). Se sondea por DirectInput aunque la ventana no tenga el foco, asi que
    ///     sin esto escribir "77" pulsaria lo que haya asignado a esas teclas.
    /// </summary>
    public static volatile bool ScRadioKeyboardSuspended;

    // Intervalo de sondeo: corto para que Alt + 1 pulsadas "a la vez" se lean en el orden real casi siempre
    private const int ScRadioChordPollMs = 25;

    private static readonly HashSet<Key> ScRadioModifierKeys = new()
    {
        Key.LeftControl, Key.RightControl, Key.LeftShift, Key.RightShift, Key.LeftAlt, Key.RightAlt
    };

    /// <summary>
    ///     Espera a que se mantenga y se suelte una entrada (o dos a la vez) de cualquier dispositivo y entrega
    ///     el atajo: lo que se mantiene primero, la accion despues. <paramref name="onProgress" /> se llama (en el hilo
    ///     de la interfaz) cada vez que cambia lo capturado; <paramref name="callback" /> una sola vez, al soltar todo.
    /// </summary>
    public void AssignChord(Action<IReadOnlyList<InputDevice>> onProgress, Action<IReadOnlyList<InputDevice>> callback)
    {
        Task.Run(async Task () =>
        {
            var deviceList = _inputDevices.Values.ToList();
            var capture = new ScRadioChordCapture(ScRadioSnapshotPressed(deviceList));
            var shown = 0;

            while (true)
            {
                await Task.Delay(ScRadioChordPollMs);

                var done = capture.Update(ScRadioSnapshotPressed(deviceList));

                if (capture.Result.Count != shown && !done)
                {
                    shown = capture.Result.Count;
                    var partial = capture.Result.ToList();
                    await Application.Current.Dispatcher.InvokeAsync(() => onProgress?.Invoke(partial));
                }

                if (done) break;
            }

            var result = capture.Result.ToList();
            await Application.Current.Dispatcher.InvokeAsync(() => callback(result));
        });
    }

    // Todo lo que esta pulsado ahora mismo en los dispositivos dados (los que fallan se descartan, como en AssignButton).
    private List<ScRadioPressedInput> ScRadioSnapshotPressed(List<dynamic> deviceList)
    {
        var pressed = new List<ScRadioPressedInput>();

        for (var i = 0; i < deviceList.Count; i++)
        {
            if (deviceList[i] == null || deviceList[i].IsDisposed) continue;

            try
            {
                if (deviceList[i] is XInputController)
                {
                    var state = (deviceList[i] as XInputController).GetCurrentState();
                    foreach (var flag in (GamepadButtonFlags[])Enum.GetValues(typeof(GamepadButtonFlags)))
                    {
                        if (flag == GamepadButtonFlags.None || !state.HasFlag(flag)) continue;
                        pressed.Add(new ScRadioPressedInput
                        {
                            Input = new InputDevice
                            {
                                DeviceName = "XInputController",
                                Button = (int)flag,
                                InstanceGuid = deviceList[i].Information.InstanceGuid,
                                ButtonValue = 1
                            }
                        });
                    }
                }
                else if (deviceList[i] is Joystick)
                {
                    var state = (deviceList[i] as Joystick).GetCurrentState();
                    var name = deviceList[i].Information.ProductName.Trim().Replace("\0", "");
                    Guid guid = deviceList[i].Information.InstanceGuid;

                    for (var j = 0; j < Math.Min(state.Buttons.Length, 128); j++)
                        if (state.Buttons[j])
                            pressed.Add(new ScRadioPressedInput
                            {
                                Input = new InputDevice
                                    { DeviceName = name, Button = j, InstanceGuid = guid, ButtonValue = 1 }
                            });

                    // Seta: cuenta como pulsada cuando no esta en el centro (-1 o, en algunos drivers, 65535)
                    var pov = state.PointOfViewControllers;
                    for (var j = 0; j < Math.Min(pov.Length, 4); j++)
                        if (pov[j] >= 0 && pov[j] < 36000)
                            pressed.Add(new ScRadioPressedInput
                            {
                                Input = new InputDevice
                                    { DeviceName = name, Button = 128 + j, InstanceGuid = guid, ButtonValue = pov[j] }
                            });
                }
                else if (deviceList[i] is Keyboard)
                {
                    var state = (deviceList[i] as Keyboard).GetCurrentState();
                    var name = deviceList[i].Information.ProductName.Trim().Replace("\0", "");
                    Guid guid = deviceList[i].Information.InstanceGuid;

                    for (var j = 0; j < Math.Min(state.AllKeys.Count, 128); j++)
                    {
                        var key = state.AllKeys[j];
                        if (!state.IsPressed(key)) continue;
                        pressed.Add(new ScRadioPressedInput
                        {
                            Input = new InputDevice
                                { DeviceName = name, Button = j, InstanceGuid = guid, ButtonValue = 1 },
                            ModifierLike = ScRadioModifierKeys.Contains(key)
                        });
                    }
                }
                else if (deviceList[i] is Mouse)
                {
                    var state = (deviceList[i] as Mouse).GetCurrentState();
                    var name = deviceList[i].Information.ProductName.Trim().Replace("\0", "");
                    Guid guid = deviceList[i].Information.InstanceGuid;

                    // como en AssignButton, sin el boton izquierdo (indice 0): es el clic en "Asignar"
                    for (var j = 1; j < state.Buttons.Length; j++)
                        if (state.Buttons[j])
                            pressed.Add(new ScRadioPressedInput
                            {
                                Input = new InputDevice
                                    { DeviceName = name, Button = j, InstanceGuid = guid, ButtonValue = 1 }
                            });
                }
            }
            catch (Exception e)
            {
                Logger.Error(e,
                    $"Failed to get current state of input device {deviceList[i].Information.ProductName.Trim().Replace("\0", "")} " +
                    $"(ID: {deviceList[i].Information.ProductGuid}) while assigning button, ignoring until next restart/rediscovery");

                deviceList[i].Unacquire();
                deviceList[i].Dispose();
                deviceList[i] = null;
            }
        }

        return pressed;
    }
}
