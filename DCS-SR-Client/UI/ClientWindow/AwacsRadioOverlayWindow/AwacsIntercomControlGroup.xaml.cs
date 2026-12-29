using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Themes;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

/// <summary>
///     Interaction logic for IntercomControlGroup.xaml
/// </summary>
public partial class IntercomControlGroup : UserControl
{
    private readonly ClientStateSingleton _clientStateSingleton = ClientStateSingleton.Instance;
    private bool _dragging;

    // SC-Radio: numero de intercom que ensena el selector (flechas izquierda / derecha y display); limites en ScRadioStepper.
    private int _intercomValue = ScRadioStepper.IntercomMin;

    public IntercomControlGroup()
    {
        InitializeComponent();
        IntercomValue = ScRadioStepper.IntercomMin;
        IntercomNumberSpinner.IsEnabledChanged += (_, _) => IntercomNumberText.Opacity = IntercomNumberSpinner.IsEnabled ? 1 : 0.55;

        // SC-Radio: altavoz y porcentaje a la derecha de la barra, como en las tarjetas de radio; siguen a la barra (la mueva el
        // usuario o el estado)
        RadioVolume.ValueChanged += RadioVolume_ValueChanged;
        ScRadioShowVolume(RadioVolume.Value);

        // SC-Radio: parpadeo del nombre del intercom cuando esta fijado y una seleccion se rechaza (solo mientras esta en pantalla)
        Loaded += (_, _) =>
        {
            ScRadioPinState.Instance.SelectionRejected -= ScRadioStartPinBlink;
            ScRadioPinState.Instance.SelectionRejected += ScRadioStartPinBlink;
        };
        Unloaded += (_, _) => ScRadioPinState.Instance.SelectionRejected -= ScRadioStartPinBlink;
    }

    // SC-Radio: intercom silenciado con el altavoz (la barra no se mueve, queda atenuada, el porcentaje es 0 y el altavoz va
    // tachado) y marca de que es el programa, no el usuario, quien mueve la barra. Igual que en las tarjetas de radio.
    private bool _scRadioMuted;
    private bool _scRadioSettingBar;

    private void RadioVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_scRadioSettingBar) ScRadioBarMovedByUser(e.NewValue);
        ScRadioShowVolume(e.NewValue);
    }

    // SC-Radio: el usuario mueve la barra (arrastrar, pulsar en un punto, teclado): el volumen es el de la barra y se quita el
    // silencio. Pulsar en un punto no dispara DragCompleted, asi que ya no se espera a soltar el raton.
    private void ScRadioBarMovedByUser(double sliderValue)
    {
        var radio = RadioHelper.GetRadio(RadioId);
        if (radio == null || radio.modulation == Modulation.DISABLED || radio.volMode != DCSRadio.VolumeMode.OVERLAY) return;

        RadioHelper.ScRadioSetVolume(radio, (float)sliderValue / 100.0f);
        _scRadioMuted = false;
    }

    private void ScRadioSetBar(double sliderValue)
    {
        _scRadioSettingBar = true;
        try
        {
            RadioVolume.Value = sliderValue;
        }
        finally
        {
            _scRadioSettingBar = false;
        }
    }

    private void RadioVolumeMute_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (!RadioVolume.IsEnabled) return;

        RadioHelper.ScRadioToggleMute(RadioId);

        var radio = RadioHelper.GetRadio(RadioId);
        if (radio == null) return;

        _scRadioMuted = radio.scRadioMuted;
        ScRadioSetBar(radio.volume * 100.0); // solo se mueve si estaba al 0 % y sube al 100 %
        ScRadioShowVolume(RadioVolume.Value);
    }

    private void ScRadioShowVolume(double sliderValue)
    {
        var percent = ScRadioMute.Percent(sliderValue, _scRadioMuted);
        var glyph = ScRadioVolumeDisplay.GlyphFor(ScRadioVolumeDisplay.IconFor(percent));
        if (RadioVolumeIcon.Text != glyph) RadioVolumeIcon.Text = glyph;

        var text = ScRadioVolumeDisplay.PercentText(percent);
        if (RadioVolumePercent.Text != text) RadioVolumePercent.Text = text;

        // Silenciada, la barra se atenua como una desactivada. Sin silencio no se fija nada: la opacidad de la plantilla (que ya
        // atenua la barra desactivada) manda, y un valor local la taparia.
        if (_scRadioMuted)
        {
            if (RadioVolume.Opacity != ScRadioMute.MutedBarOpacity) RadioVolume.Opacity = ScRadioMute.MutedBarOpacity;
        }
        else if (RadioVolume.ReadLocalValue(OpacityProperty) != DependencyProperty.UnsetValue)
        {
            RadioVolume.ClearValue(OpacityProperty);
        }

        var tip = _scRadioMuted ? Properties.ScRadio.VolumeUnmuteTooltip : Properties.ScRadio.VolumeMuteTooltip;
        if (!Equals(RadioVolumeMute.ToolTip, tip)) RadioVolumeMute.ToolTip = tip;
    }

    // SC-Radio: al fijarlo (desde el estado, no por un clic) solo se repinta el display y se apagan las flechas del limite;
    // solo los clics de las flechas llaman a RadioHelper.SetIntercom.
    private int IntercomValue
    {
        get => _intercomValue;
        set
        {
            _intercomValue = ScRadioStepper.Clamp(value, ScRadioStepper.IntercomMin, ScRadioStepper.IntercomMax);
            IntercomNumberText.Text = _intercomValue.ToString(CultureInfo.InvariantCulture);
            IntercomDown.IsEnabled = ScRadioStepper.CanDecrease(_intercomValue, ScRadioStepper.IntercomMin);
            IntercomUp.IsEnabled = ScRadioStepper.CanIncrease(_intercomValue, ScRadioStepper.IntercomMax);
        }
    }

    public int RadioId { private get; set; }

    private void RadioSelectSwitch(object sender, RoutedEventArgs e)
    {
        var currentRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

        // SC-Radio: con una radio fijada no se cambia la seleccionada (y el nombre de la fijada parpadea)
        if (currentRadio.modulation != Modulation.DISABLED && ScRadioPinState.Instance.TrySelect(RadioId))
            if (_clientStateSingleton.DcsPlayerRadioInfo.control ==
                DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
                _clientStateSingleton.DcsPlayerRadioInfo.selected = (short)RadioId;
    }

    // SC-Radio: una seleccion rechazada por la radio fijada (tecla, clic en el panel, intercom) hace parpadear el nombre de la
    // fijada, si es la de este grupo. El aviso llega desde el hilo de la tecla: se pasa al de la interfaz.
    private void ScRadioStartPinBlink(int pinnedId)
    {
        if (pinnedId != RadioId) return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ScRadioPinState.Instance.IsPinnedRadio(RadioId)) ScRadioPinColor.Blink(RadioLabel);
        }));
    }

    private void RadioVolume_DragStarted(object sender, RoutedEventArgs e)
    {
        _dragging = true;
    }


    private void RadioVolume_DragCompleted(object sender, RoutedEventArgs e)
    {
        var currentRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

        if (currentRadio.modulation != Modulation.DISABLED)
            if (currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
            {
                var clientRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

                clientRadio.volume = (float)RadioVolume.Value / 100.0f;
            }

        _dragging = false;
    }

    // SC-Radio: el punto del intercom, sin redibujar si no cambia
    private void ScLed(Color color)
    {
        ScRadioMfd.Paint(RadioActive, System.Windows.Shapes.Shape.FillProperty, color);
    }

    internal void RepaintRadioStatus()
    {
        ScRadioPinColor.Apply(RadioLabel, ScRadioPinState.Instance.IsPinnedRadio(RadioId));

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        _scRadioMuted = RadioHelper.GetRadio(RadioId)?.scRadioMuted == true && _clientStateSingleton.IsConnected;
        ScRadioShowVolume(RadioVolume.Value);

        if (!_clientStateSingleton.IsConnected || dcsPlayerRadioInfo == null || !dcsPlayerRadioInfo.IsCurrent())
        {
            ScLed(Colors.Red);

            RadioVolume.IsEnabled = false;

            //reset dragging just incase
            _dragging = false;

            IntercomNumberSpinner.IsEnabled = false;
        }
        else
        {
            var transmitting = _clientStateSingleton.RadioSendingState;
            var receiveState = _clientStateSingleton.RadioReceivingState[RadioId];

            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];
            // SC-Radio: si no es un intercom solo se pinta en rojo, mas abajo, no dos veces por vuelta
            if (currentRadio.modulation != Modulation.INTERCOM)
            {
            }
            else if (receiveState != null && receiveState.IsReceiving)
            {
                ScLed((Color)ColorConverter.ConvertFromString("#96FF6D"));
            }
            else if (RadioId == dcsPlayerRadioInfo.selected ||
                     (transmitting.IsSending && transmitting.SendingOn == RadioId))
            {
                if (transmitting.IsSending && transmitting.SendingOn == RadioId)
                    ScLed((Color)ColorConverter.ConvertFromString("#96FF6D"));
                else
                    ScLed(Colors.Green);
            }
            else
            {
                if (currentRadio.simul && dcsPlayerRadioInfo.simultaneousTransmission)
                    // if (transmitting.IsSending)
                    // {
                    //     ScLed(Colors.LightBlue);
                    // }
                    // else
                    // {
                    ScLed(Colors.DarkBlue);
                // }
                else
                    ScLed(Colors.Orange);
            }


            if (currentRadio.modulation == Modulation.INTERCOM) //intercom
            {
                ScRadioMfd.Write(RadioLabel, Properties.Resources.OverlayIntercom);

                RadioVolume.IsEnabled = currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY;

                if (dcsPlayerRadioInfo.unitId >= DCSPlayerRadioInfo.UnitIdOffset)
                {
                    IntercomNumberSpinner.IsEnabled = true;
                    IntercomValue = _clientStateSingleton.IntercomOffset;
                }
                else
                {
                    IntercomNumberSpinner.IsEnabled = false;
                    IntercomValue = 1;
                    _clientStateSingleton.IntercomOffset = 1;
                }
            }
            else
            {
                ScRadioMfd.Write(RadioLabel, Properties.Resources.OverlayNoIntercom);
                ScLed(Colors.Red);
                RadioVolume.IsEnabled = false;
                IntercomValue = 1;
                IntercomNumberSpinner.IsEnabled = false;
                _clientStateSingleton.IntercomOffset = 1;
            }

            if (_dragging == false) ScRadioSetBar(currentRadio.volume * 100.0);
        }
    }

    private void IntercomDown_Click(object sender, RoutedEventArgs e)
    {
        StepIntercom(-1);
    }

    private void IntercomUp_Click(object sender, RoutedEventArgs e)
    {
        StepIntercom(1);
    }

    private void StepIntercom(int delta)
    {
        var next = ScRadioStepper.Step(IntercomValue, delta, ScRadioStepper.IntercomMin, ScRadioStepper.IntercomMax);
        if (next == IntercomValue) return;

        IntercomValue = next;
        RadioHelper.SetIntercom(next);
    }
}