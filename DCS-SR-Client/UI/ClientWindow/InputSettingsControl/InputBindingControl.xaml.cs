using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;
using SharpDX.DirectInput;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.InputSettingsControl;

/// <summary>
///     Interaction logic for InputBindingControl.xaml
/// </summary>
public partial class InputBindingControl : UserControl, IHandle<ProfileChangedMessage>
{
    public static readonly DependencyProperty ControlInputDependencyPropertyProperty =
        DependencyProperty.Register(nameof(ControlInputBinding), typeof(InputBinding), typeof(InputBindingControl),
            new PropertyMetadata(null)
        );

    public static readonly DependencyProperty ControlInputNameDependencyPropertyProperty =
        DependencyProperty.Register(nameof(InputName), typeof(string), typeof(InputBindingControl),
            new PropertyMetadata("None")
        );


    public InputBindingControl()
    {
        InitializeComponent();

        Loaded += (sender, args) => LoadInputSettings();

        EventBus.Instance.SubscribeOnUIThread(this);
    }


    public InputBinding ControlInputBinding
    {
        set => SetValue(ControlInputDependencyPropertyProperty, value);
        get
        {
            var val = (InputBinding)GetValue(ControlInputDependencyPropertyProperty);
            return val;
        }
    }

    public InputBinding ModifierBinding { get; set; }

    public string InputName
    {
        set => SetValue(ControlInputNameDependencyPropertyProperty, value);
        get
        {
            var val = (string)GetValue(ControlInputNameDependencyPropertyProperty);
            return val;
        }
    }

    public Task HandleAsync(ProfileChangedMessage message, CancellationToken cancellationToken)
    {
        LoadInputSettings();

        return Task.CompletedTask;
    }

    public void LoadInputSettings()
    {
        DeviceLabel.Content = new TextBlock { Text = InputName, TextWrapping = TextWrapping.Wrap };
        ModifierBinding = Utils.ScRadioChord.ModifierOf(ControlInputBinding); //add 100 gets the enum of the modifier

        var currentInputProfile = GlobalSettingsStore.Instance.ProfileSettingsStore.GetCurrentInputProfile();

        // SC-Radio: la accion y su "Modifier" se muestran juntos en una sola fila
        if (currentInputProfile != null) ShowChord(Utils.ScRadioChord.FromProfile(currentInputProfile, ControlInputBinding));
    }

    // SC-Radio: "Alt + 1" en la columna Boton y el dispositivo en la columna Dispositivo ("Teclado", o "Joystick + Teclado")
    private void ShowChord(IReadOnlyList<InputDevice> chord)
    {
        if (chord.Count == 0)
        {
            Device.Text = Properties.ScRadio.CtlNone;
            DeviceText.Text = Properties.ScRadio.CtlNone;
        }
        else
        {
            Device.Text = Utils.ScRadioChord.JoinDevices(chord.Select(d =>
                (d.InstanceGuid, GetDeviceName(d.DeviceName, d.InstanceGuid))));
            DeviceText.Text = Utils.ScRadioChord.JoinButtons(chord.Select(d =>
                GetDeviceText(d.Button, d.ButtonValue, d.DeviceName, d.InstanceGuid)));
        }

        // las cajas estan desactivadas y pueden cortar el texto: el texto entero, en el cuadro emergente
        Device.ToolTip = Device.Text;
        DeviceText.ToolTip = DeviceText.Text;
    }

    // SC-Radio: solo cambia lo que se muestra; el nombre guardado en el perfil no se toca
    private static string GetDeviceName(string name, System.Guid instanceGuid)
    {
        if (Utils.ScRadioKeyNames.IsMouse(name, instanceGuid)) return Properties.ScRadio.MouseDevice;
        if (Utils.ScRadioKeyNames.IsXbox(name, instanceGuid)) return Properties.ScRadio.XboxDevice;
        return Utils.ScRadioKeyNames.IsKeyboard(name, instanceGuid) ? Properties.ScRadio.KeyboardDevice : name;
    }

    private string GetDeviceText(int button, int buttonValue, string name, System.Guid instanceGuid)
    {
        // SC-Radio: nombre real de la tecla (ver ScRadioKeyNames); null si no es un teclado
        var scRadioKeyName = Utils.ScRadioKeyNames.TryGetName(button, name, instanceGuid);
        if (scRadioKeyName != null) return scRadioKeyName;

        // SC-Radio: el raton se muestra como "Boton N", no como un numero suelto
        if (button < 128 && Utils.ScRadioKeyNames.IsMouse(name, instanceGuid))
            return Utils.ScRadioKeyNames.MouseButtonText(button);

        if (name.ToLowerInvariant() == "keyboard")
            try
            {
                var key = (Key)button;
                return key.ToString();
            }
            catch
            {
            }

        // SC-Radio: joystick ("Boton 5"), seta ("POV 1 arriba") o mando Xbox ("A", "LB"...); ver ScRadioInputNames
        var isXInput = instanceGuid == Input.XInputController.DeviceGuid || name == "XInputController";
        return Utils.ScRadioInputNames.Describe(button, buttonValue, isXInput, Properties.ScRadio.InputLabels);
    }

    // SC-Radio: "Asignar" captura lo que se mantiene pulsado y lo guarda al soltarlo todo: "1", o "Alt + 1" si son dos
    // (aunque sean de dispositivos distintos). Por dentro son dos bindings, la accion y su "Modifier".
    private void Device_Click(object sender, RoutedEventArgs e)
    {
        DeviceClear.IsEnabled = false;
        DeviceButton.IsEnabled = false;

        Device.Text = "";
        Device.ToolTip = null;
        DeviceText.Text = Properties.ScRadio.CtlPress;
        DeviceText.ToolTip = null;

        InputDeviceManager.Instance.AssignChord(ShowChord, chord =>
        {
            DeviceClear.IsEnabled = true;
            DeviceButton.IsEnabled = true;

            SaveChord(chord);
        });
    }

    // La accion es la ultima entrada y lo que se mantiene, la anterior (su "Modifier"). Con una sola entrada se borra
    // el modificador que hubiera.
    private void SaveChord(IReadOnlyList<InputDevice> chord)
    {
        var plan = Utils.ScRadioChord.Plan(ControlInputBinding, chord);
        var store = GlobalSettingsStore.Instance.ProfileSettingsStore;

        store.SetControlSetting(plan.Main);
        if (plan.Modifier != null) store.SetControlSetting(plan.Modifier);
        else store.RemoveControlSetting(ModifierBinding);

        ShowChord(chord);
    }


    private void DeviceClear_Click(object sender, RoutedEventArgs e)
    {
        GlobalSettingsStore.Instance.ProfileSettingsStore.RemoveControlSetting(ControlInputBinding);
        GlobalSettingsStore.Instance.ProfileSettingsStore.RemoveControlSetting(ModifierBinding);

        ShowChord(new List<InputDevice>());
    }
}