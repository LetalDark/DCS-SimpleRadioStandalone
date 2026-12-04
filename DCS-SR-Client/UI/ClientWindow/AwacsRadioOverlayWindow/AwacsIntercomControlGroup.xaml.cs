using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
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
        RadioVolume.ValueChanged += (_, e) => ScRadioShowVolume(e.NewValue);
        ScRadioShowVolume(RadioVolume.Value);
    }

    private void ScRadioShowVolume(double sliderValue)
    {
        var percent = ScRadioVolumeDisplay.ToPercent(sliderValue);
        var glyph = ScRadioVolumeDisplay.GlyphFor(ScRadioVolumeDisplay.IconFor(percent));
        if (RadioVolumeIcon.Text != glyph) RadioVolumeIcon.Text = glyph;

        var text = ScRadioVolumeDisplay.PercentText(percent);
        if (RadioVolumePercent.Text != text) RadioVolumePercent.Text = text;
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

        // SC-Radio: con una radio fijada no se cambia la seleccionada
        if (currentRadio.modulation != Modulation.DISABLED && ScRadioPinState.Instance.AllowsSelect(RadioId))
            if (_clientStateSingleton.DcsPlayerRadioInfo.control ==
                DCSPlayerRadioInfo.RadioSwitchControls.HOTAS)
                _clientStateSingleton.DcsPlayerRadioInfo.selected = (short)RadioId;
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

    internal void RepaintRadioStatus()
    {
        ScRadioPinColor.Apply(RadioLabel, ScRadioPinState.Instance.IsPinnedRadio(RadioId));

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (!_clientStateSingleton.IsConnected || dcsPlayerRadioInfo == null || !dcsPlayerRadioInfo.IsCurrent())
        {
            RadioActive.Fill = new SolidColorBrush(Colors.Red);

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
            if (receiveState != null && receiveState.IsReceiving)
            {
                RadioActive.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#96FF6D"));
            }
            else if (RadioId == dcsPlayerRadioInfo.selected ||
                     (transmitting.IsSending && transmitting.SendingOn == RadioId))
            {
                if (transmitting.IsSending && transmitting.SendingOn == RadioId)
                    RadioActive.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#96FF6D"));
                else
                    RadioActive.Fill = new SolidColorBrush(Colors.Green);
            }
            else
            {
                if (currentRadio.simul && dcsPlayerRadioInfo.simultaneousTransmission)
                    // if (transmitting.IsSending)
                    // {
                    //     RadioActive.Fill = new SolidColorBrush(Colors.LightBlue);
                    // }
                    // else
                    // {
                    RadioActive.Fill = new SolidColorBrush(Colors.DarkBlue);
                // }
                else
                    RadioActive.Fill = new SolidColorBrush(Colors.Orange);
            }


            if (currentRadio.modulation == Modulation.INTERCOM) //intercom
            {
                RadioLabel.Text = Properties.Resources.OverlayIntercom;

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
                RadioLabel.Text = Properties.Resources.OverlayNoIntercom;
                RadioActive.Fill = new SolidColorBrush(Colors.Red);
                RadioVolume.IsEnabled = false;
                IntercomValue = 1;
                IntercomNumberSpinner.IsEnabled = false;
                _clientStateSingleton.IntercomOffset = 1;
            }

            if (_dragging == false) RadioVolume.Value = currentRadio.volume * 100.0;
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