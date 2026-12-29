using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Themes;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow.InstructorMode;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.RadioOverlayWindow.PresetChannels;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

/// <summary>
///     Interaction logic for RadioControlGroup.xaml
/// </summary>
public partial class RadioControlGroup : UserControl
{
    private const int MaxSimultaneousTransmissions = 3;
    private readonly ClientStateSingleton _clientStateSingleton = ClientStateSingleton.Instance;
    private readonly ProfileSettingsStore _profileSettingsStore = GlobalSettingsStore.Instance.ProfileSettingsStore;
    private bool _dragging;

    private int _radioId;


    public RadioControlGroup()
    {
        DataContext = this; // set data context

        InitializeComponent();

        RadioFrequency.MaxLines = 1;
        RadioFrequency.MaxLength = 7;

        RadioFrequency.LostFocus += RadioFrequencyOnLostFocus;

        RadioFrequency.KeyDown += RadioFrequencyOnKeyDown;

        RadioFrequency.GotFocus += RadioFrequencyOnGotFocus;

        // SC-Radio: campo de la clave de cifrado (pestana Cif.): solo cifras, y si el panel se cierra no deja el teclado suspendido
        DataObject.AddPastingHandler(ScKeyBox, ScKeyBox_Pasting);
        ScKeyBox.AllowDrop = false;
        Unloaded += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this)) ScRadioEndKeyEdit(false, false); // no las de los elementos de dentro
        };

        // SC-Radio: parpadeo del nombre de la radio fijada cuando una seleccion se rechaza (solo mientras el grupo esta en pantalla)
        Loaded += (_, _) =>
        {
            ScRadioPinState.Instance.SelectionRejected -= ScRadioStartPinBlink;
            ScRadioPinState.Instance.SelectionRejected += ScRadioStartPinBlink;
        };
        Unloaded += (_, _) => ScRadioPinState.Instance.SelectionRejected -= ScRadioStartPinBlink;

        // SC-Radio: altavoz y porcentaje en el hueco de RT; siguen a la barra (la mueva el usuario o el programa)
        RadioVolume.ValueChanged += RadioVolume_ValueChanged;
        ScRadioShowVolume(RadioVolume.Value);
    }

    // SC-Radio: radio silenciada con el altavoz (la barra no se mueve, queda atenuada, el porcentaje es 0 y el altavoz va tachado)
    // y marca de que es el programa, no el usuario, quien mueve la barra.
    private bool _scRadioMuted;
    private bool _scRadioSettingBar;

    private void RadioVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_scRadioSettingBar) ScRadioBarMovedByUser(e.NewValue);
        ScRadioShowVolume(e.NewValue);
    }

    // SC-Radio: el usuario mueve la barra (arrastrar, pulsar en un punto, teclado): el volumen de la radio es el de la barra y
    // se quita el silencio. Antes solo se aplicaba al soltar el raton tras arrastrar, y pulsar en un punto no llegaba a aplicarse.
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

        // Sin radio, desconectado o con el volumen en manos de DCS la barra esta apagada y el altavoz tambien.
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

        // El hueco es el de RT: mientras RT se ve (repetidor: solo con el limite de nodos del servidor > 0 y la radio con
        // modo repetidor), RT lo ocupa y el porcentaje se oculta.
        var visibility = Retransmit.Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible;
        if (RadioVolumeReadout.Visibility != visibility) RadioVolumeReadout.Visibility = visibility;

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

    // SC-Radio: boton ON/OFF. Apagada, la tarjeta (todo menos el boton) se atenua y no recibe el raton (un clic en ella arrastra
    // la ventana, como en un hueco); sin ella no se fija ningun valor local, asi que la tarjeta es identica a la de siempre.
    private void PowerButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RadioHelper.ScRadioTogglePower(RadioId);
        ScRadioShowPower();
    }

    // Gris del boton OFF = el color del texto de la tarjeta (#CFF7FB) atenuado a ScRadioPower.OffOpacity sobre el fondo del
    // panel (#08121A): el mismo tono que las tarjetas apagadas. Congelado: se comparte entre las tarjetas.
    private static readonly SolidColorBrush ScOffGrayBrush = CreateOffGray();

    private static SolidColorBrush CreateOffGray()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0x58, 0x6E, 0x74));
        brush.Freeze();
        return brush;
    }

    // Pinta el boton y el estado apagado de la tarjeta segun la radio real. Se llama en cada repintado.
    private void ScRadioShowPower()
    {
        var info = _clientStateSingleton.DcsPlayerRadioInfo;
        DCSRadio radio = null;
        if (_clientStateSingleton.IsConnected && info != null && info.IsCurrent() && RadioId >= 0 && RadioId < info.radios.Length)
            radio = info.radios[RadioId];

        var exists = radio != null && radio.modulation != Modulation.DISABLED && radio.modulation != Modulation.INTERCOM;
        var off = exists && radio.scRadioOff;

        var visibility = exists ? Visibility.Visible : Visibility.Hidden;
        if (PowerButton.Visibility != visibility) PowerButton.Visibility = visibility;

        var text = off ? ScRadioPower.OffText : ScRadioPower.OnText;
        if (!Equals(PowerButton.Content, text)) PowerButton.Content = text;

        // OFF en gris tenue (apagado es el estado normal: el rojo, con varias apagadas, mete ruido). El gris NO puede ser Red ni
        // Orange: la plantilla de ScMfd.Button pinta marco/relleno rojo o ambar segun el color del texto. El borde sale de
        // BorderBrush (la plantilla lo usa para el marco); con la radio encendida se quita el valor local y vuelve el del estilo.
        var color = off ? ScOffGrayBrush : Brushes.White;
        if (!ReferenceEquals(PowerButton.Foreground, color)) PowerButton.Foreground = color;

        if (off)
        {
            if (!ReferenceEquals(PowerButton.BorderBrush, ScOffGrayBrush)) PowerButton.BorderBrush = ScOffGrayBrush;
        }
        else if (PowerButton.ReadLocalValue(BorderBrushProperty) != DependencyProperty.UnsetValue)
        {
            PowerButton.ClearValue(BorderBrushProperty);
        }

        // Atenuado = no hace nada: la ultima radio encendida no se apaga (ni con el boton ni con la tecla)
        var enabled = exists && ScRadioPower.CanToggle(off, RadioId, radio.modulation, ScRadioPower.CountOn(info.radios));
        if (PowerButton.IsEnabled != enabled) PowerButton.IsEnabled = enabled;

        // Una radio apagada no muestra el punto de siempre (oculto ocupa su sitio: nada se mueve). Si ademas es la seleccionada
        // (se puede elegir una apagada) se nota con un punto verde a plena luz, fuera de la tarjeta atenuada.
        var led = off ? Visibility.Hidden : Visibility.Visible;
        if (RadioActive.Visibility != led) RadioActive.Visibility = led;
        ScShowSelectedOffDot(off && RadioId == info.selected);

        if (off)
        {
            if (TabControl.Opacity != ScRadioPower.OffOpacity) TabControl.Opacity = ScRadioPower.OffOpacity;
            if (TabControl.IsHitTestVisible) TabControl.IsHitTestVisible = false;
        }
        else
        {
            if (TabControl.ReadLocalValue(OpacityProperty) != DependencyProperty.UnsetValue)
                TabControl.ClearValue(OpacityProperty);
            if (TabControl.ReadLocalValue(IsHitTestVisibleProperty) != DependencyProperty.UnsetValue)
                TabControl.ClearValue(IsHitTestVisibleProperty);
        }
    }

    // Pone el punto de "seleccionada y apagada" encima del punto de siempre (su sitio sale de la tarjeta: no depende de medidas fijas).
    private void ScShowSelectedOffDot(bool show)
    {
        if (!show)
        {
            if (ScSelectedOffDot.Visibility != Visibility.Collapsed) ScSelectedOffDot.Visibility = Visibility.Collapsed;
            return;
        }

        if (RadioActive.ActualWidth <= 0) return; // aun sin colocar

        try
        {
            var at = RadioActive.TranslatePoint(new Point(0, 0), ScCardRoot);
            var margin = new Thickness(at.X, at.Y, 0, 0);
            if (ScSelectedOffDot.Margin != margin) ScSelectedOffDot.Margin = margin;
            if (ScSelectedOffDot.Visibility != Visibility.Visible) ScSelectedOffDot.Visibility = Visibility.Visible;
        }
        catch (InvalidOperationException)
        {
            // no esta en el arbol visual todavia: se coloca en el siguiente repintado
        }
    }

    public PresetChannelsViewModel ChannelViewModel { get; set; }

    public InstructorModeViewModel InstructorModeViewModel { get; set; }
    public int RadioId
    {
        private get => _radioId;
        set
        {
            _radioId = value;
            UpdateBinding();
        }
    }

    //updates the binding so the changes are picked up for the linked FixedChannelsModel
    private void UpdateBinding()
    {
        ChannelViewModel = _clientStateSingleton.FixedChannels[_radioId - 1];
        InstructorModeViewModel = new InstructorModeViewModel(_radioId);

        InstructorModeView.GetBindingExpression(DataContextProperty)?.UpdateTarget();

    }

    private void RadioFrequencyOnGotFocus(object sender, RoutedEventArgs routedEventArgs)
    {
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo == null || !dcsPlayerRadioInfo.IsCurrent() ||
            RadioId > dcsPlayerRadioInfo.radios.Length - 1 || RadioId < 0)
        {
            //remove focus to somewhere else
            RadioVolume.Focus();
            Keyboard.ClearFocus(); //then clear altogether
        }
    }

    private
        void RadioFrequencyOnKeyDown(object sender, KeyEventArgs keyEventArgs)
    {
        if (keyEventArgs.Key == Key.Enter)
        {
            //remove focus to somewhere else
            RadioVolume.Focus();
            Keyboard.ClearFocus(); //then clear altogether
        }
    }

    private void RadioFrequencyOnLostFocus(object sender, RoutedEventArgs routedEventArgs)
    {
        double freq = 0;

        // Some locales/cultures (e.g. German) do not parse "." as decimal points since they use decimal commas ("123,45"), leading to "123.45" being parsed as "12345" and frequencies being set too high
        // Using an invariant culture makes sure the decimal point is parsed properly for all locales - replacing any commas makes sure people entering numbers in a weird format still get correct results
        if (double.TryParse(RadioFrequency.Text.Replace(',', '.').Trim(), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out freq))
            RadioHelper.UpdateRadioFrequency(freq, RadioId, false);
        else
            RadioFrequency.Text = "";
    }


    private void Up0001_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(0.001, RadioId);
    }

    private void Up001_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(0.01, RadioId);
    }

    private void Up01_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(0.1, RadioId);
    }

    private void Up1_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(1, RadioId);
    }

    private void Up10_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(10, RadioId);
    }

    private void Down10_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(-10, RadioId);
    }

    private void Down1_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(-1, RadioId);
    }

    private void Down01_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(-0.1, RadioId);
    }

    private void Down001_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(-0.01, RadioId);
    }

    private void Down0001_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.UpdateRadioFrequency(-0.001, RadioId);
    }


    private void RadioSelectSwitch(object sender, RoutedEventArgs e)
    {
        RadioHelper.SelectRadio(RadioId);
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

    private void RadioFrequencyText_Click(object sender, MouseButtonEventArgs e)
    {
        RadioHelper.SelectRadio(RadioId);
    }

    private void RadioFrequencyText_RightClick(object sender, MouseButtonEventArgs e)
    {
        RadioHelper.ToggleGuard(RadioId);
    }

    private void RadioVolume_DragStarted(object sender, RoutedEventArgs e)
    {
        _dragging = true;
    }


    private void RadioVolume_DragCompleted(object sender, RoutedEventArgs e)
    {
        var currentRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

        if (currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
        {
            var clientRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

            clientRadio.volume = (float)RadioVolume.Value / 100.0f;
        }

        _dragging = false;
    }

    private void ToggleButtons(bool enable, bool mids = false)
    {
        if (enable)
        {
            if (!mids)
            {
                Up10.Visibility = Visibility.Visible;
                Up1.Visibility = Visibility.Visible;
                Up01.Visibility = Visibility.Visible;
                Up001.Visibility = Visibility.Visible;
                Up0001.Visibility = Visibility.Visible;

                Down10.Visibility = Visibility.Visible;
                Down1.Visibility = Visibility.Visible;
                Down01.Visibility = Visibility.Visible;
                Down001.Visibility = Visibility.Visible;
                Down0001.Visibility = Visibility.Visible;

                Up10.IsEnabled = true;
                Up1.IsEnabled = true;
                Up01.IsEnabled = true;
                Up001.IsEnabled = true;
                Up0001.IsEnabled = true;

                Down10.IsEnabled = true;
                Down1.IsEnabled = true;
                Down01.IsEnabled = true;
                Down001.IsEnabled = true;
                Down0001.IsEnabled = true;
            }
            else
            {
                Up10.Visibility = Visibility.Visible;
                Up1.Visibility = Visibility.Visible;
                Up01.Visibility = Visibility.Visible;

                Down10.Visibility = Visibility.Visible;
                Down1.Visibility = Visibility.Visible;
                Down01.Visibility = Visibility.Visible;
                
                Up10.IsEnabled = true;
                Up1.IsEnabled = true;
                Up01.IsEnabled = true;
                
                Down10.IsEnabled = true;
                Down1.IsEnabled = true;
                Down01.IsEnabled = true;
                
                Up001.Visibility = Visibility.Hidden;
                Up0001.Visibility = Visibility.Hidden;
                
                Down001.Visibility = Visibility.Hidden;
                Down0001.Visibility = Visibility.Hidden;
            }

            ChannelTab.Visibility = Visibility.Visible;
            
        
            var currentRadio = _clientStateSingleton.DcsPlayerRadioInfo.radios[RadioId];

            if (_clientStateSingleton.DcsPlayerRadioInfo.simultaneousTransmissionControl ==
                DCSPlayerRadioInfo.SimultaneousTransmissionControl.ENABLED_INTERNAL_SRS_CONTROLS
                && currentRadio.rxOnly == false)
            {
                if (_clientStateSingleton.DcsPlayerRadioInfo.simultaneousTransmission
                    && _clientStateSingleton.DcsPlayerRadioInfo.simultaneousTransmissionControl == DCSPlayerRadioInfo
                        .SimultaneousTransmissionControl.ENABLED_INTERNAL_SRS_CONTROLS)
                {
                    var simulTransmission = 0;
                    for (var i = 0; i < _clientStateSingleton.DcsPlayerRadioInfo.radios.Length; i++)
                        if (_clientStateSingleton.DcsPlayerRadioInfo.radios[i].simul)
                            if (i != RadioId)
                                simulTransmission++;

                    if (simulTransmission < MaxSimultaneousTransmissions)
                    {
                        ToggleSimultaneousTransmissionButton.IsEnabled = true;
                    }
                    else
                    {
                        ToggleSimultaneousTransmissionButton.IsEnabled = false;
                        _scSimulColor = Colors.White;
                    }
                }
                else
                {
                    ToggleSimultaneousTransmissionButton.IsEnabled = false;
                    _scSimulColor = Colors.White;
                }
            }
            else
            {
                ToggleSimultaneousTransmissionButton.IsEnabled = false;
                _scSimulColor = Colors.White;
            }
        }
        else
        {
            Up10.Visibility = Visibility.Hidden;
            Up1.Visibility = Visibility.Hidden;
            Up01.Visibility = Visibility.Hidden;
            Up001.Visibility = Visibility.Hidden;
            Up0001.Visibility = Visibility.Hidden;

            Down10.Visibility = Visibility.Hidden;
            Down1.Visibility = Visibility.Hidden;
            Down01.Visibility = Visibility.Hidden;
            Down001.Visibility = Visibility.Hidden;
            Down0001.Visibility = Visibility.Hidden;

            ToggleSimultaneousTransmissionButton.IsEnabled = false;
            _scSimulColor = Colors.White;

            ChannelTab.Visibility = Visibility.Collapsed;
        }
    }

    // SC-Radio: color que pide esta vuelta para el boton ST (null = no se toca); varios pasos lo pisan y solo cuenta el ultimo
    private Color? _scSimulColor;

    // SC-Radio: el punto de la radio, sin redibujar si no cambia
    private void ScLed(Color color)
    {
        ScRadioMfd.Paint(RadioActive, System.Windows.Shapes.Shape.FillProperty, color);
    }

    internal void RepaintRadioStatus()
    {
        _scSimulColor = null;
        RepaintRadioStatusCore();
        if (_scSimulColor is { } simulColor)
            ScRadioMfd.Paint(ToggleSimultaneousTransmissionButton, ForegroundProperty, simulColor);

        // SC-Radio: tras el repintado de siempre (que puede salir antes de tiempo): si la pestana elegida ya no existe se vuelve a
        // Radio, y las pestanas Cif. y Can. ponen sus textos
        ScRadioFixSelectedTab();
        ScRadioRefreshTab();
        ScRadioRefreshCountList();
    }

    private void RepaintRadioStatusCore()
    {
        // SC-Radio: la etiqueta de la radio fijada (Controls > Fijar radio) cambia de color
        ScRadioPinColor.Apply(RadioLabel, ScRadioPinState.Instance.IsPinnedRadio(RadioId));

        SetupEncryption();
        ScRadioShowPower();
        HandleRetransmitStatus();
        _scRadioMuted = RadioHelper.GetRadio(RadioId)?.scRadioMuted == true && _clientStateSingleton.IsConnected;
        ScRadioShowVolume(RadioVolume.Value);
        HandleInstructorMode();
        HandleSimultaneousStatus();

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (!_clientStateSingleton.IsConnected || dcsPlayerRadioInfo == null || !dcsPlayerRadioInfo.IsCurrent() ||
            RadioId > dcsPlayerRadioInfo.radios.Length - 1)
        {
            ScLed(Colors.Red);
            ScRadioMfd.Write(RadioLabel, Properties.Resources.OverlayNoRadio);
            RadioFrequency.Text = Properties.ScRadio.RadioNotConnected; // SC-Radio: antes "Unknown"
            ScRadioWideStatusText(true);

            RadioMetaData.Text = "";

            RadioVolume.IsEnabled = false;

            ToggleButtons(false);

            ToggleSimultaneousTransmissionButton.IsEnabled = false;
            _scSimulColor = Colors.White;

            //reset dragging just incase
            _dragging = false;
        }
        else
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];
            var transmitting = _clientStateSingleton.RadioSendingState;

            // SC-Radio: una radio que no existe se pinta solo mas abajo (en rojo), no dos veces por vuelta
            var scExists = currentRadio != null && currentRadio.modulation != Modulation.DISABLED;
            ScRadioWideStatusText(!scExists);

            if (!scExists)
            {
            }
            else if (transmitting.IsSending)
            {
                if (transmitting.SendingOn == RadioId)
                    ScLed((Color)ColorConverter.ConvertFromString("#96FF6D"));
                else if (currentRadio != null && currentRadio.simul)
                    ScLed((Color)ColorConverter.ConvertFromString("#4F86FF"));
            }
            else
            {
                if (RadioId == dcsPlayerRadioInfo.selected)
                    ScLed(Colors.Green);
                else if (currentRadio != null && currentRadio.simul)
                    ScLed(Colors.DarkBlue);
                else
                    ScLed(Colors.Orange);
            }

            if (currentRadio == null || currentRadio.modulation == Modulation.DISABLED) // disabled
            {
                ScLed(Colors.Red);
                ScRadioMfd.Write(RadioLabel, Properties.Resources.OverlayNoRadio);
                RadioFrequency.Text = Properties.ScRadio.RadioNoRadio; // SC-Radio: conectado pero esta radio no existe o esta apagada
                ScRadioWideStatusText(true);
                RadioMetaData.Text = "";


                RadioVolume.IsEnabled = false;

                ToggleButtons(false);

                ToggleSimultaneousTransmissionButton.IsEnabled = false;
                _scSimulColor = Colors.White;

                return;
            }

            if (currentRadio.modulation == Modulation.INTERCOM) //intercom
            {
                RadioFrequency.Text = "INT. "+RadioId;
                RadioMetaData.Text = "";
                ToggleButtons(false);
                ScRadioMfd.Write(RadioLabel, "INSTR. INT. "+(RadioId));
                
                return;
            }
            else if (currentRadio.modulation == Modulation.MIDS) //MIDS
            {
                switch (RadioCalculator.Link16.FrequencyToChannel(currentRadio.freq))
                {
                    case > 0:
                        if (!RadioFrequency.IsFocused || currentRadio.freqMode == DCSRadio.FreqMode.COCKPIT) 
                            RadioFrequency.Text = RadioCalculator.Link16.FrequencyToChannel(currentRadio.freq).ToString();
                        RadioMetaData.Text = Properties.Resources.OverlayMIDS;
                        break;
                    default:
                        RadioFrequency.Text = "";
                        RadioMetaData.Text = Properties.Resources.ValueOFF;
                        break;
                }
            }
            else
            {
                // SC-Radio: el texto entero se compone antes de asignarlo (antes se asignaba a trozos en cada vuelta)
                var scFrequency = RadioFrequency.Text;
                if (!RadioFrequency.IsFocused
                    || currentRadio.freqMode == DCSRadio.FreqMode.COCKPIT
                    || currentRadio.modulation == Modulation.DISABLED)
                    scFrequency =
                        (currentRadio.freq / RadioCalculator.MHz).ToString("0.000",
                            CultureInfo.InvariantCulture); //make number UK / US style with decimals not commas!

                var scMeta = RadioMetaData.Text;
                switch (currentRadio.modulation)
                {
                    case Modulation.AM:
                        scMeta = Properties.Resources.OverlayAM;
                        break;
                    case Modulation.FM:
                        scMeta = Properties.Resources.OverlayFM;
                        break;
                    case Modulation.SINCGARS:
                        scMeta = Properties.Resources.OverlaySG;
                        break;
                    case Modulation.HAVEQUICK:
                        scMeta = Properties.Resources.OverlayHQ;
                        break;
                    default:
                        break;
                }

                if (currentRadio.secFreq > 100) scMeta += " G";

                if (currentRadio.channel > -1) scMeta += " C" + currentRadio.channel;
                if (currentRadio.enc && currentRadio.encKey > 0)
                    scMeta += " E" + currentRadio.encKey; // ENCRYPTED

                if (currentRadio.rxOnly) scFrequency += " RX";

                if (RadioFrequency.Text != scFrequency) RadioFrequency.Text = scFrequency; // sin tocar lo que se escribe
                RadioMetaData.Text = scMeta;
            }

            ScRadioMfd.Write(RadioLabel, dcsPlayerRadioInfo.radios[RadioId].name);

            if (currentRadio.volMode == DCSRadio.VolumeMode.OVERLAY)
                RadioVolume.IsEnabled = true;
            //reset dragging just incase
            //    _dragging = false;
            else
                RadioVolume.IsEnabled = false;
            //reset dragging just incase
            //  _dragging = false;
            ToggleButtons(currentRadio.freqMode == DCSRadio.FreqMode.OVERLAY,
                currentRadio.modulation == Modulation.MIDS);

            if (_dragging == false) ScRadioSetBar(currentRadio.volume * 100.0);
        }

        ScRadioFixSelectedTab();
    }

    // SC-Radio: si la pestana elegida se oculta (otra radio, otro avion), vuelve a la primera
    private void ScRadioFixSelectedTab()
    {
        var item = TabControl.SelectedItem as TabItem;

        if (item?.Visibility != Visibility.Visible) TabControl.SelectedIndex = 0;
    }

    private void HandleInstructorMode()
    {
        var serverSettings = SyncedServerSettings.Instance;
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null
            && dcsPlayerRadioInfo.IsCurrent()
            && serverSettings.GetSettingAsBool(ServerSettingsKeys.ALLOW_INSTRUCTOR_MODE)
            && _profileSettingsStore.GetClientSettingBool(ProfileSettingsKeys.InstructorMode)
            && ClientStateSingleton.Instance.ExternalAWACSModeConnected)
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];

            if (currentRadio.modulation != Modulation.DISABLED)
            {
                InstructorTab.Visibility = Visibility.Visible;
            }
            else
            {
                InstructorTab.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            InstructorTab.Visibility = Visibility.Collapsed;
        }
    }


    public void HandleRetransmitStatus()
    {
        var serverSettings = SyncedServerSettings.Instance;
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent() && serverSettings.RetransmitNodeLimit > 0)
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];

            if (currentRadio.rtMode == DCSRadio.RetransmitMode.DISABLED)
            {
                Retransmit.Visibility = Visibility.Hidden;
            }
            else if (currentRadio.rtMode == DCSRadio.RetransmitMode.COCKPIT)
            {
                Retransmit.Visibility = Visibility.Visible;
                Retransmit.IsEnabled = false;
            }
            else
            {
                Retransmit.Visibility = Visibility.Visible;
                Retransmit.IsEnabled = true;
            }

            if (currentRadio.retransmit)
                ScRadioMfd.Paint(Retransmit, ForegroundProperty, Colors.Red);
            else
                ScRadioMfd.Paint(Retransmit, ForegroundProperty, Colors.White);
        }
        else
        {
            Retransmit.Visibility = Visibility.Hidden;
        }
    }

    private void HandleSimultaneousStatus()
    {
        if (_clientStateSingleton.DcsPlayerRadioInfo != null &&
            _clientStateSingleton.DcsPlayerRadioInfo.simultaneousTransmission)
        {
            var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];

            if (currentRadio != null)
            {
                if (currentRadio.simul)
                    _scSimulColor = Colors.Orange;
                else
                    _scSimulColor = Colors.White;
            }
        }
    }

    // SC-Radio: la pestana Cif. solo existe si la radio deja cifrar desde el panel; el boton de cifrado (que ahora lleva el estado,
    // Cifrado: SI / NO) solo se puede pulsar cuando el cifrado se alterna desde el panel. La clave se cambia con las flechas.
    private void SetupEncryption()
    {
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent()
                                       && RadioId <= dcsPlayerRadioInfo.radios.Length - 1)
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];

            //update stuff
            if (currentRadio.encMode == DCSRadio.EncryptionMode.NO_ENCRYPTION
                || currentRadio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_FULL
                || currentRadio.modulation == Modulation.INTERCOM)
            {
                //Disable everything
                EncryptionButton.IsEnabled = false;
                EncryptionTab.Visibility = Visibility.Collapsed;
            }
            else if (currentRadio.encMode ==
                     DCSRadio.EncryptionMode.ENCRYPTION_COCKPIT_TOGGLE_OVERLAY_CODE)
            {
                //allow the key, disallow encryption toggle
                EncryptionButton.IsEnabled = false;
                EncryptionTab.Visibility = Visibility.Visible;
            }
            else if (currentRadio.encMode ==
                     DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY)
            {
                EncryptionButton.IsEnabled = true;
                EncryptionTab.Visibility = Visibility.Visible;
            }
        }
        else
        {
            //Disable everything
            EncryptionButton.IsEnabled = false;
            EncryptionTab.Visibility = Visibility.Collapsed;
        }
    }

    // SC-Radio: marco comun de las pestanas Radio, Cif. y Can. (CardFrame). Solo hay un marco: al cambiar de pestana se pasa de una a
    // otra (las pestanas Cif. y Can. no tienen contenido propio) y se ve el recuadro central que toca.
    private enum ScTab
    {
        Radio,
        Key,
        Channel,
        Other
    }

    private ScTab ScCurrentTab =>
        ReferenceEquals(TabControl.SelectedItem, RadioTab) ? ScTab.Radio
        : ReferenceEquals(TabControl.SelectedItem, EncryptionTab) ? ScTab.Key
        : ReferenceEquals(TabControl.SelectedItem, ChannelTab) ? ScTab.Channel
        : ScTab.Other;

    private void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // las listas de dentro de las pestanas (instructor) tambien avisan por aqui
        if (!ReferenceEquals(e.OriginalSource, TabControl)) return;

        ScRadioCloseCountList(); // la lista abierta se cierra al cambiar de pestana

        var host = ScCurrentTab switch
        {
            ScTab.Radio => RadioTab,
            ScTab.Key => EncryptionTab,
            ScTab.Channel => ChannelTab,
            _ => null
        };

        foreach (var tab in new[] { RadioTab, EncryptionTab, ChannelTab })
            if (!ReferenceEquals(tab, host) && ReferenceEquals(tab.Content, CardFrame))
                tab.Content = null;

        if (host != null && !ReferenceEquals(host.Content, CardFrame)) host.Content = CardFrame;

        if (ScCurrentTab == ScTab.Channel) ScRadioReloadChannels();

        ScRadioApplyTab();
        ScRadioRefreshTab();
    }

    // El recuadro central que toca: en Radio las flechas de frecuencia, la frecuencia y la modulacion; en Cif. y Can. el texto de
    // arriba, el display con sus flechas, el contador y el boton de abajo. Cuando suena alguien, su nombre ocupa el sitio de
    // la frecuencia en las tres (RepaintRadioReceive).
    private void ScRadioApplyTab()
    {
        var tab = ScCurrentTab;
        var alt = tab == ScTab.Key || tab == ScTab.Channel;

        var talking = TransmitterName.Visibility == Visibility.Visible;

        // Escribiendo la clave y cambia de pestana o habla alguien (el recuadro se esconde): se aplica lo escrito, como al perder el foco.
        if (_scKeyEditing && (tab != ScTab.Key || talking)) ScRadioEndKeyEdit(true);

        ScSet(FreqRowUp, !alt);
        ScSet(FreqRowDown, !alt);
        ScSet(ScRowLabel, alt);
        ScSet(EncryptionButton, tab == ScTab.Key);
        ScSet(ChannelCreateButton, tab == ScTab.Channel && ScChannelCount() == 0);

        if (alt)
        {
            ScSet(RadioFrequency, false);
            ScSet(RadioMetaData, false);
        }

        ScSet(ScCenter, alt && !talking);
        ScDisplay.Foreground = RadioFrequency.Foreground;
        ScCount.Foreground = RadioMetaData.Foreground;
    }

    // SC-Radio: contador de gente en la frecuencia, contandote a ti, en la fila de abajo y en las tres pestanas; sin contador si la
    // radio no existe (sin conexion, sin radio, intercom), esta apagada o el servidor no lo muestra
    private void ScRadioShowCount()
    {
        var radio = RadioHelper.GetRadio(RadioId);
        var exists = radio != null && radio.modulation != Modulation.DISABLED && radio.modulation != Modulation.INTERCOM;
        var count = exists ? _clientStateSingleton.ScRadioTunedCountShown(radio) : 0;
        ScText(ScCount, count > 0 ? ScCountIcon + count : "");
    }

    private static void ScSet(UIElement element, bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility != visibility) element.Visibility = visibility;
    }

    private int ScChannelCount()
    {
        return ChannelViewModel?.PresetChannels?.Count ?? 0;
    }

    private void ScRadioReloadChannels()
    {
        var info = _clientStateSingleton.DcsPlayerRadioInfo;
        if (ChannelViewModel == null || info == null || !info.IsCurrent() || RadioId < 0 || RadioId >= info.radios.Length) return;

        ChannelViewModel.Reload();
    }

    // Textos y estado de lo que se ve en Cif. y Can.: se repinta con el resto (cada 80 ms), sin tocar lo que no cambia.
    private void ScRadioRefreshTab()
    {
        var tab = ScCurrentTab;

        ScRadioApplyTab();
        ScRadioShowCount();
        if (tab != ScTab.Key && tab != ScTab.Channel) return;

        var radio = RadioHelper.GetRadio(RadioId);
        if (radio == null) return;

        string display;
        bool arrows;
        if (tab == ScTab.Key)
        {
            ScText(ScRowLabel, Properties.ScRadio.OvEncKeyLabel);
            display = Properties.ScRadio.OvEncKeyText(radio.encKey);
            arrows = radio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_COCKPIT_TOGGLE_OVERLAY_CODE
                     || radio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY;

            var text = radio.enc ? Properties.ScRadio.OvEncStateOn : Properties.ScRadio.OvEncStateOff;
            if (!Equals(EncryptionButton.Content, text)) EncryptionButton.Content = text;

            // ambar cuando esta cifrando, como Simultanea; el color del texto es lo que lee la plantilla del boton
            var color = radio.enc ? Brushes.Orange : Brushes.White;
            if (!ReferenceEquals(EncryptionButton.Foreground, color)) EncryptionButton.Foreground = color;
        }
        else
        {
            ScText(ScRowLabel, Properties.ScRadio.OvChanLabel);
            var channels = ChannelViewModel?.PresetChannels;
            var n = channels?.Count ?? 0;
            display = n == 0 ? Properties.ScRadio.OvChanNoFile
                : radio.channel >= 1 && radio.channel <= n ? channels[radio.channel - 1].Text
                : Properties.ScRadio.OvChanNone;
            arrows = n > 0 && radio.freqMode == DCSRadio.FreqMode.OVERLAY;
        }

        if (_scKeyEditing && !arrows) ScRadioEndKeyEdit(false); // la radio ya no deja cambiar la clave

        ScText(ScDisplay, display);
        ScFitDisplay(display);
        if (!Equals(ScDisplay.ToolTip, tab == ScTab.Channel ? Properties.ScRadio.OvChanPick : null))
            ScDisplay.ToolTip = tab == ScTab.Channel ? Properties.ScRadio.OvChanPick : null;

        if (ScStepDown.IsEnabled != arrows) ScStepDown.IsEnabled = arrows;
        if (ScStepUp.IsEnabled != arrows) ScStepUp.IsEnabled = arrows;
    }

    // El nombre de un canal puede no caber en el display (82 px a 12 pt): se reduce la letra hasta que quepa (9 pt como minimo; si aun
    // asi no cabe, puntos suspensivos). Solo se calcula cuando cambia el texto.
    private string _scFittedText;

    private void ScFitDisplay(string text)
    {
        if (_scFittedText == text) return;
        _scFittedText = text;

        var typeface = new Typeface(ScDisplay.FontFamily, ScDisplay.FontStyle, ScDisplay.FontWeight, ScDisplay.FontStretch);
        var dpi = VisualTreeHelper.GetDpi(ScDisplay).PixelsPerDip;
        const double maxWidth = 124; // el display mide 126 (154 de recuadro menos las dos flechas de 13 y los 2 px de margen)
        var size = 12.0;
        for (; size > 9; size--)
        {
            var width = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black, dpi).Width;
            if (width <= maxWidth) break;
        }

        if (ScDisplay.FontSize != size) ScDisplay.FontSize = size;
        ScDisplay.Padding = new Thickness(0, (12 - size) / 2, 0, 0); // con letra mas pequena sigue centrado en vertical
    }

    private static void ScText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private void ScStepDown_Click(object sender, RoutedEventArgs e)
    {
        ScStep(-1);
    }

    private void ScStepUp_Click(object sender, RoutedEventArgs e)
    {
        ScStep(1);
    }

    private void ScCenter_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!ScStepDown.IsEnabled) return;

        e.Handled = true;
        ScStep(e.Delta > 0 ? 1 : -1);
    }

    private void ScStep(int delta)
    {
        switch (ScCurrentTab)
        {
            case ScTab.Key:
                RadioHelper.ScRadioStepEncryptionKey(RadioId, delta);
                break;
            case ScTab.Channel:
                RadioHelper.ScRadioStepChannel(RadioId, delta);
                break;
        }

        ScRadioRefreshTab();
    }

    // Clave de cifrado escrita (pestana Cif.): un clic en "Clave N" cambia el display por un campo (ScKeyBox, mismo sitio y
    // estilo) con el numero seleccionado; solo admite cifras. Intro o perder el foco (pulsar en otro sitio del panel, cambiar
    // de pestana, desactivarse la ventana) aplica si vale de 1 a 252 y si no deja la clave de antes; Esc la deja como estaba.
    // Mientras se escribe el teclado no cuenta para los atajos (InputDeviceManager.ScRadioKeyboardSuspended).
    private bool _scKeyEditing;
    private Window _scKeyWindow;

    internal bool ScRadioKeyEditing => _scKeyEditing;

    private void ScRadioBeginKeyEdit()
    {
        if (_scKeyEditing || ScCurrentTab != ScTab.Key || !ScStepDown.IsEnabled) return;

        var radio = RadioHelper.GetRadio(RadioId);
        if (radio == null) return;

        _scKeyEditing = true;
        InputDeviceManager.ScRadioKeyboardSuspended = true;

        ScKeyBox.Text = radio.encKey.ToString(CultureInfo.InvariantCulture);
        ScDisplay.Visibility = Visibility.Hidden;
        ScKeyBox.Visibility = Visibility.Visible;

        // Un clic en cualquier otro sitio del panel: un hueco no es enfocable, asi que el campo no perderia el foco solo.
        _scKeyWindow = Window.GetWindow(this);
        if (_scKeyWindow != null) _scKeyWindow.PreviewMouseDown += ScKeyWindow_PreviewMouseDown;

        ScKeyBox.Focus();
        ScKeyBox.SelectAll();
    }

    // apply: aplica lo escrito (si vale) o lo descarta. clearFocus: el campo aun tiene el foco y hay que soltarlo (si lo acaba
    // de perder, ya esta suelto).
    private void ScRadioEndKeyEdit(bool apply, bool clearFocus = true)
    {
        if (!_scKeyEditing) return;
        _scKeyEditing = false;
        InputDeviceManager.ScRadioKeyboardSuspended = false;

        if (_scKeyWindow != null) _scKeyWindow.PreviewMouseDown -= ScKeyWindow_PreviewMouseDown;
        _scKeyWindow = null;

        var text = ScKeyBox.Text;
        var hadFocus = ScKeyBox.IsKeyboardFocused;
        ScKeyBox.Visibility = Visibility.Collapsed;
        ScDisplay.Visibility = Visibility.Visible;

        // El foco no se queda en el campo (ni en otro control del panel que despues reaccione a las teclas).
        if (clearFocus && hadFocus) Keyboard.ClearFocus();

        if (apply)
        {
            var radio = RadioHelper.GetRadio(RadioId);
            if (radio != null && ScRadioChannelPicker.TryParseKey(text, out var key)) RadioHelper.SetEncryptionKey(RadioId, key);
        }

        ScRadioRefreshTab();
    }

    private void ScKeyWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_scKeyEditing) return;
        if (e.OriginalSource is DependencyObject source && IsInsideKeyBox(source)) return;

        ScRadioEndKeyEdit(true);
    }

    private bool IsInsideKeyBox(DependencyObject source)
    {
        for (var current = source; current != null; current = current is Visual or System.Windows.Media.Media3D.Visual3D
                 ? VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ScKeyBox))
                return true;

        return false;
    }

    private void ScKeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                ScRadioEndKeyEdit(true);
                break;
            case Key.Escape:
                e.Handled = true;
                ScRadioEndKeyEdit(false);
                break;
            case Key.Space:
                e.Handled = true;
                break;
        }
    }

    private void ScKeyBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var c in e.Text)
            if (c < '0' || c > '9')
            {
                e.Handled = true;
                return;
            }
    }

    // Pegar solo vale si son cifras (el mismo filtro que al teclear).
    private void ScKeyBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        if (text == null || text.Any(c => c < '0' || c > '9')) e.CancelCommand();
    }

    private void ScKeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        ScRadioEndKeyEdit(true, false);
    }

    private void ChannelCreate_Click(object sender, RoutedEventArgs e)
    {
        ChannelViewModel?.PresetCreateCommand.Execute(null);
    }

    // Pulsar el nombre del canal abre la rejilla (los nombres NOMBRE-N agrupados por NOMBRE, con botones de numero; si los nombres
    // no siguen ese patron, la lista de siempre). Elegir un canal, pulsar otra vez el nombre o pulsar fuera la cierra.
    //
    // La rejilla se abre al SOLTAR el boton, no al pulsarlo: un Popup con StaysOpen=False captura el raton y cierra con
    // cualquier boton que llegue "fuera" de el, tambien con el que se suelta; abierta al pulsar, se cerraba al soltar.
    // Con la rejilla abierta, pulsar el nombre la cierra al BAJAR el raton (clic "fuera") y la pulsacion no llega al nombre:
    // el soltar siguiente no es una pulsacion suya y no la reabre (igual que la lista de jugadores del overlay).
    private Popup _scChannelPopup;
    private bool _scDisplayPressed;
    private bool _scDisplayPressedWhileOpen;
    private long _scChannelClosedByPressTick; // 0: ninguna

    private bool ScChannelClosedByPress =>
        _scChannelClosedByPressTick != 0 && Environment.TickCount64 - _scChannelClosedByPressTick < 1500;

    private void ScDisplay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var tab = ScCurrentTab;
        if ((tab != ScTab.Channel && tab != ScTab.Key) || !ScStepDown.IsEnabled) return;

        e.Handled = true;
        _scDisplayPressed = true;
        if (tab == ScTab.Key) return; // en Cif. el clic escribe la clave (al soltar), no hay rejilla

        _scDisplayPressedWhileOpen = _scChannelPopup is { IsOpen: true } || ScChannelClosedByPress;
        _scChannelClosedByPressTick = 0;
    }

    private void ScDisplay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _scDisplayPressed;
        var wasOpen = _scDisplayPressedWhileOpen;
        _scDisplayPressed = false;
        _scDisplayPressedWhileOpen = false;
        _scChannelClosedByPressTick = 0;

        if (!pressed || !ScStepDown.IsEnabled) return;

        if (ScCurrentTab == ScTab.Key)
        {
            e.Handled = true;
            ScRadioBeginKeyEdit();
            return;
        }

        if (ScCurrentTab != ScTab.Channel) return;

        e.Handled = true;
        if (wasOpen)
        {
            if (_scChannelPopup != null) _scChannelPopup.IsOpen = false;
            return;
        }

        ScRadioOpenChannelGrid();
    }

    private void ScDisplay_MouseLeave(object sender, MouseEventArgs e)
    {
        _scDisplayPressed = false;
    }

    // La ventanita de la rejilla (se crea la primera vez; el arnes de pruebas la prepara antes de abrirla).
    internal Popup ScRadioChannelPopup()
    {
        if (_scChannelPopup != null) return _scChannelPopup;

        _scChannelPopup = new Popup
        {
            PlacementTarget = ScDisplay,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = ScRadioPlaceChannelGrid,
            StaysOpen = false,
            AllowsTransparency = true
        };
        DependencyPropertyDescriptor.FromProperty(Popup.IsOpenProperty, typeof(Popup))
            .AddValueChanged(_scChannelPopup, ScChannelPopup_IsOpenChanged);
        return _scChannelPopup;
    }

    private void ScRadioOpenChannelGrid()
    {
        ScRadioReloadChannels();
        if (ScChannelCount() == 0) return;

        var popup = ScRadioChannelPopup();
        var grid = ScRadioBuildChannelGrid();
        ScRadioFitChannelGrid(grid);
        popup.Child = grid;
        popup.IsOpen = true;
    }

    private void ScChannelPopup_IsOpenChanged(object sender, EventArgs e)
    {
        if (_scChannelPopup.IsOpen) return;

        var overDisplay = new Rect(0, 0, ScDisplay.ActualWidth, ScDisplay.ActualHeight)
            .Contains(Mouse.GetPosition(ScDisplay));
        if (overDisplay && Mouse.LeftButton == MouseButtonState.Pressed) _scChannelClosedByPressTick = Environment.TickCount64;
    }

    // Donde esta el nombre del canal en pantalla (pixeles), el area de trabajo de su monitor y los pixeles por unidad de WPF.
    // El Popup de WPF solo prueba "debajo" y "encima" y, si no cabe en ninguno, deja que la rejilla se salga de la pantalla
    // (por arriba, la fila de nombres sueltos): la posicion y el alto los decide ScRadioPopupPlacement.
    private bool ScRadioChannelGridArea(out Rect target, out Rect area, out double scaleX, out double scaleY)
    {
        return ScRadioPopupArea(ScDisplay, out target, out area, out scaleX, out scaleY);
    }

    private static bool ScRadioPopupArea(FrameworkElement element, out Rect target, out Rect area, out double scaleX, out double scaleY)
    {
        target = area = Rect.Empty;
        scaleX = scaleY = 1;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
            scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
            target = new Rect(element.PointToScreen(new Point(0, 0)),
                element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
            var work = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle((int)target.Left, (int)target.Top,
                Math.Max(1, (int)target.Width), Math.Max(1, (int)target.Height))).WorkingArea;
            area = new Rect(work.Left, work.Top, work.Width, work.Height);
            return true;
        }
        catch (InvalidOperationException) // sin ventana a la que pertenezca (no deberia pasar con la ventanita abierta desde la tarjeta)
        {
            return false;
        }
    }

    private const double ScChannelGridGap = 2;

    // Si la rejilla entera no cabe en el monitor (debajo ni encima del nombre), se acorta y sale la barra de desplazamiento.
    internal void ScRadioFitChannelGrid(Border grid)
    {
        if (!ScRadioChannelGridArea(out var target, out var area, out _, out var scaleY)) return;

        grid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = grid.DesiredSize.Height;
        var allowed = ScRadioPopupPlacement.FitHeight(desired * scaleY, target.Top, target.Bottom, area.Top, area.Bottom,
            ScChannelGridGap * scaleY) / scaleY;
        if (allowed >= desired - 0.5 || grid.Child is not ScrollViewer scroll) return;

        var chrome = grid.Padding.Top + grid.Padding.Bottom + grid.BorderThickness.Top + grid.BorderThickness.Bottom;
        scroll.MaxHeight = Math.Max(20, allowed - chrome);
    }

    private CustomPopupPlacement[] ScRadioPlaceChannelGrid(Size popupSize, Size targetSize, Point offset)
    {
        if (!ScRadioChannelGridArea(out var target, out var area, out var scaleX, out var scaleY))
            return new[] { new CustomPopupPlacement(new Point(0, targetSize.Height), PopupPrimaryAxis.None) };

        var (x, y) = ScRadioPopupPlacement.Place(target.Left, target.Top, target.Bottom, popupSize.Width * scaleX,
            popupSize.Height * scaleY, area.Left, area.Top, area.Right, area.Bottom, ScChannelGridGap * scaleY);
        return new[] { new CustomPopupPlacement(new Point((x - target.Left) / scaleX, (y - target.Top) / scaleY), PopupPrimaryAxis.None) };
    }

    // ---- Lista de jugadores de la frecuencia (se abre al pulsar el contador de gente: icono de persona + N) ----
    // Es la lista compacta de siempre (ScRadioClientList) pero solo con quien oye esa frecuencia, tu incluido: las filas salen de
    // ClientStateSingleton.ScRadioTunedRows, la misma lista de la que sale el numero del contador, asi que coinciden siempre.
    // Se abre al SOLTAR (igual que la rejilla de canales: un Popup con StaysOpen=False captura el raton y se cerraria al soltar)
    // y se cierra al pulsar otra vez el contador o fuera. Solo hay una abierta a la vez. El contador (icono + N) esta en la fila de
    // abajo, a la derecha, igual en las tres pestanas.
    private Popup _scCountPopup;
    private ScRadioClientList _scCountList;
    private FrameworkElement _scCountTarget;
    private FrameworkElement _scCountPressTarget;
    private bool _scCountPressedWhileOpen;
    private long _scCountClosedByPressTick; // 0: ninguna
    private static RadioControlGroup _scCountOpenGroup;

    private const string ScCountIcon = "\U0001F464";
    private const double ScCountListGap = 2;

    /// <summary>Posicion del raton respecto a un elemento; el arnes de pruebas la sustituye (un evento enrutado a mano no la lleva).</summary>
    internal static Func<MouseEventArgs, IInputElement, Point> ScRadioMousePosition = (e, element) => e.GetPosition(element);

    private bool ScCountClosedByPress =>
        _scCountClosedByPressTick != 0 && Environment.TickCount64 - _scCountClosedByPressTick < 1500;

    // Hay contador a la vista y el punto cae encima de su recuadro.
    internal bool ScRadioOverCounter(TextBlock block, Point point)
    {
        if (!block.IsVisible || block.ActualWidth <= 0) return false;
        if (point.X < 0 || point.Y < 0 || point.X > block.ActualWidth || point.Y > block.ActualHeight) return false;

        return block.Text.IndexOf(ScCountIcon, StringComparison.Ordinal) >= 0;
    }

    private void ScCountDown(FrameworkElement target, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _scCountPressTarget = target;
        _scCountPressedWhileOpen = _scCountPopup is { IsOpen: true } || ScCountClosedByPress;
        _scCountClosedByPressTick = 0;
    }

    private void ScCountUp(TextBlock target, MouseButtonEventArgs e)
    {
        var pressedOn = _scCountPressTarget;
        var wasOpen = _scCountPressedWhileOpen;
        _scCountPressTarget = null;
        _scCountPressedWhileOpen = false;
        _scCountClosedByPressTick = 0;

        if (!ReferenceEquals(pressedOn, target) || !ScRadioOverCounter(target, ScRadioMousePosition(e, target))) return;

        e.Handled = true;
        if (wasOpen)
        {
            ScRadioCloseCountList();
            return;
        }

        ScRadioOpenCountList(target);
    }

    private void ScCount_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ScRadioOverCounter(ScCount, ScRadioMousePosition(e, ScCount))) ScCountDown(ScCount, e);
    }

    private void ScCount_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ScCountUp(ScCount, e);
    }

    private void ScCount_MouseLeave(object sender, MouseEventArgs e)
    {
        _scCountPressTarget = null;
    }

    // La ventanita (se crea la primera vez; el arnes de pruebas la prepara antes de abrirla).
    internal Popup ScRadioCountPopup()
    {
        if (_scCountPopup != null) return _scCountPopup;

        _scCountList = new ScRadioClientList();
        _scCountPopup = new Popup
        {
            Child = _scCountList,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = ScRadioPlaceCountList,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None
        };
        DependencyPropertyDescriptor.FromProperty(Popup.IsOpenProperty, typeof(Popup))
            .AddValueChanged(_scCountPopup, ScCountPopup_IsOpenChanged);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) ScRadioCloseCountList();
        };
        return _scCountPopup;
    }

    internal ScRadioClientList ScRadioCountList => _scCountList;

    private void ScCountPopup_IsOpenChanged(object sender, EventArgs e)
    {
        if (_scCountPopup.IsOpen) return;

        if (ReferenceEquals(_scCountOpenGroup, this)) _scCountOpenGroup = null;

        var target = _scCountTarget;
        if (target is TextBlock block && Mouse.LeftButton == MouseButtonState.Pressed
                                      && ScRadioOverCounter(block, Mouse.GetPosition(block)))
            _scCountClosedByPressTick = Environment.TickCount64;
    }

    private void ScRadioOpenCountList(TextBlock target)
    {
        var rows = ScRadioCountRows();
        if (rows.Count == 0) return; // sin contador a la vista: nada que abrir

        // solo una abierta a la vez
        if (_scCountOpenGroup != null && !ReferenceEquals(_scCountOpenGroup, this)) _scCountOpenGroup.ScRadioCloseCountList();

        var popup = ScRadioCountPopup();
        _scCountTarget = target;
        popup.PlacementTarget = this;
        ScRadioUpdateCountList(rows);
        popup.IsOpen = true;
        _scCountOpenGroup = this;
    }

    internal void ScRadioCloseCountList()
    {
        if (_scCountPopup is { IsOpen: true }) _scCountPopup.IsOpen = false;
    }

    private List<string> ScRadioCountRows()
    {
        return _clientStateSingleton.ScRadioTunedRows(RadioHelper.GetRadio(RadioId));
    }

    // Repinta la lista abierta con el resto (cada 80 ms): sigue al contador; si ya no hay contador (radio apagada, sin conexion,
    // otra pestana, tarjeta oculta) se cierra.
    private void ScRadioRefreshCountList()
    {
        if (_scCountPopup is not { IsOpen: true }) return;

        var rows = ScRadioCountRows();
        if (rows.Count == 0 || !IsVisible || ScCount.Text.IndexOf(ScCountIcon, StringComparison.Ordinal) < 0)
        {
            ScRadioCloseCountList();
            return;
        }

        ScRadioUpdateCountList(rows);
    }

    private void ScRadioUpdateCountList(List<string> rows)
    {
        // el panel puede estar escalado: la lista igual que la de jugadores conectados del overlay
        var scale = (Window.GetWindow(this) as AwaRadioOverlayWindow)?.ScaleValue ?? 1;
        if (!(scale > 0)) scale = 1;
        if (_scCountList.LayoutTransform is not ScaleTransform transform || transform.ScaleX != scale)
            _scCountList.LayoutTransform = new ScaleTransform(scale, scale);

        _scCountList.Update(rows);

        // si no cabe entera en el monitor (debajo ni encima del contador), el area con scroll se acorta
        if (_scCountTarget != null && ScRadioPopupArea(_scCountTarget, out var target, out var area, out _, out var scaleY))
        {
            _scCountList.LimitHeight(double.PositiveInfinity);
            _scCountList.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var desired = _scCountList.DesiredSize.Height;
            var allowed = ScRadioPopupPlacement.FitHeight(desired * scaleY, target.Top, target.Bottom, area.Top, area.Bottom,
                ScCountListGap * scaleY) / scaleY;
            if (allowed < desired - 0.5) _scCountList.LimitHeight(allowed / scale);
        }
    }

    private CustomPopupPlacement[] ScRadioPlaceCountList(Size popupSize, Size targetSize, Point offset)
    {
        if (_scCountTarget == null
            || !ScRadioPopupArea(_scCountTarget, out var target, out var area, out var scaleX, out var scaleY))
            return new[] { new CustomPopupPlacement(new Point(0, targetSize.Height), PopupPrimaryAxis.None) };

        var (x, y) = ScRadioPopupPlacement.Place(target.Left, target.Top, target.Bottom, popupSize.Width * scaleX,
            popupSize.Height * scaleY, area.Left, area.Top, area.Right, area.Bottom, ScCountListGap * scaleY);
        // el destino del Popup es la tarjeta entera (no el texto del contador: la lista heredaria su alineacion centrada), asi que
        // el desplazamiento se mide desde la esquina de la tarjeta
        var origin = PointToScreen(new Point(0, 0));
        return new[] { new CustomPopupPlacement(new Point((x - origin.X) / scaleX, (y - origin.Y) / scaleY), PopupPrimaryAxis.None) };
    }

    // La rejilla de canales (sin abrirla; el arnes de render la pinta con esto).
    internal Border ScRadioBuildChannelGrid()
    {
        var names = ChannelViewModel.PresetChannels.Select(c => c.ScRadioName ?? c.Text).ToList();
        var layout = ScRadioChannelPicker.Build(names);
        var current = RadioHelper.GetRadio(RadioId)?.channel ?? -1;

        var buttonStyle = (Style)FindResource("ScMfd.Button");

        Button MakeButton(ScRadioChannelPicker.Entry entry, double width, string tooltip = null)
        {
            var button = new Button
            {
                Style = buttonStyle,
                Height = 18,
                Margin = new Thickness(1),
                Padding = new Thickness(4, 0, 4, 0),
                FontSize = 10,
                Content = entry.Label,
                Foreground = entry.Channel == current ? Brushes.Orange : Brushes.White,
                ToolTip = tooltip
            };
            if (!double.IsNaN(width)) button.Width = width;
            var channel = entry.Channel;
            button.Click += (_, _) =>
            {
                RadioHelper.ScRadioSelectChannel(RadioId, channel);
                if (_scChannelPopup != null) _scChannelPopup.IsOpen = false;
                ScRadioRefreshTab();
            };
            return button;
        }

        var stack = new StackPanel { Orientation = Orientation.Vertical, MinWidth = 120 };

        if (layout.Grouped)
        {
            foreach (var entry in layout.Singles) stack.Children.Add(MakeButton(entry, double.NaN));

            foreach (var group in layout.Groups)
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto), MinWidth = 76 });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new TextBlock
                {
                    Text = group.Name,
                    Margin = new Thickness(2, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    FontFamily = (FontFamily)FindResource("ScMfd.Font"),
                    FontSize = 10,
                    Foreground = (Brush)FindResource("ScMfd.TextBrush"),
                    LineHeight = 20,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight
                });

                var numbers = new WrapPanel { Width = 8 * 32 };
                foreach (var entry in group.Numbers) numbers.Children.Add(MakeButton(entry, 30, group.Name + "-" + entry.Label));
                Grid.SetColumn(numbers, 1);
                row.Children.Add(numbers);
                stack.Children.Add(row);
            }
        }
        else
        {
            foreach (var entry in layout.List) stack.Children.Add(MakeButton(entry, double.NaN));
        }

        var scroll = new ScrollViewer
        {
            Content = stack,
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        return new Border
        {
            Background = (Brush)FindResource("ScMfd.PanelBrush"),
            BorderBrush = (Brush)FindResource("ScMfd.AccentBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = scroll
        };
    }

    // SC-Radio: los textos de estado ("No conectado", "Sin radio") no caben en los 60 px de la frecuencia;
    // mientras se muestran, la frecuencia ocupa tambien el hueco de la modulacion (60 + 94 px).
    private void ScRadioWideStatusText(bool wide)
    {
        RadioFrequency.Width = wide ? 154 : 60;
        RadioMetaData.Width = wide ? 0 : 94;
    }

    // SC-Radio: cola de nicks de esta radio (cada radio la suya) y medida del texto con la fuente del display.
    private ScRadioSpeakerQueue _scSpeakers;

    // el ancho del recuadro menos 2 px de holgura
    private double ScRadioNamesWidth => TransmitterName.Width - 2;

    private double ScRadioMeasureName(string text)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(TransmitterName.FontFamily, TransmitterName.FontStyle, TransmitterName.FontWeight,
                TransmitterName.FontStretch),
            TransmitterName.FontSize, Brushes.Black, 1.0);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    internal void RepaintRadioReceive()
    {
        _scSpeakers ??= new ScRadioSpeakerQueue(() => Environment.TickCount64, ScRadioMeasureName);

        // SC-Radio: se decide todo y la visibilidad se pone una sola vez, al final
        var scShowName = false;

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo == null)
        {
            _scSpeakers.Reset();
            ScDisplayColor((Color)ColorConverter.ConvertFromString("#00FF00"));
        }
        else
        {
            var receiveState = _clientStateSingleton.RadioReceivingState[RadioId];
            //check if current

            // SC-Radio: los nicks de TODOS los que suenan por esta radio (no solo el ultimo paquete) en lugar de frecuencia y
            // modulacion; siguen en pantalla 1,5 s como minimo aunque ya no suenen (ScRadioSpeakerQueue)
            var names = _scSpeakers.Update(ScRadioSpeakingTracker.Speaking(RadioId), ScRadioNamesWidth);
            if (names.Length > 0)
            {
                TransmitterName.Text = names;
                ScRadioMfd.Paint(TransmitterName, ForegroundProperty, _scSpeakers.Secondary ? Colors.Red : Colors.White);

                scShowName = true;
            }

            if (receiveState == null || !receiveState.IsReceiving)
            {
                ScDisplayColor((Color)ColorConverter.ConvertFromString("#00FF00"));
            }
            else if (receiveState != null && receiveState.IsReceiving)
            {
                if (receiveState.IsSecondary)
                {
                    ScDisplayColor(Colors.Red);
                }
                else
                {
                    ScDisplayColor(Colors.White);
                }
            }
            else
            {
                ScDisplayColor((Color)ColorConverter.ConvertFromString("#00FF00"));
            }
        }

        var scAlt = ScCurrentTab is ScTab.Key or ScTab.Channel;
        ScSet(TransmitterName, scShowName);
        ScSet(RadioFrequency, !scShowName && !scAlt);
        ScSet(RadioMetaData, !scShowName && !scAlt);

        // SC-Radio: en Cif. y Can. el display ocupa el sitio de la frecuencia y la modulacion
        ScRadioApplyTab();
    }

    // SC-Radio: color de la frecuencia y la modulacion, sin redibujar si no cambia
    private void ScDisplayColor(Color color)
    {
        ScRadioMfd.Paint(RadioFrequency, ForegroundProperty, color);
        ScRadioMfd.Paint(RadioMetaData, ForegroundProperty, color);
    }


    private void Encryption_ButtonClick(object sender, RoutedEventArgs e)
    {
        var currentRadio = RadioHelper.GetRadio(RadioId);

        if (currentRadio != null &&
            currentRadio.modulation != Modulation.DISABLED) // disabled
            //update stuff
            if (currentRadio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY)
            {
                RadioHelper.ToggleEncryption(RadioId);

                // SC-Radio: el boton muestra el estado (Cifrado: SI / NO)
                ScRadioRefreshTab();
            }
    }

    private void ToggleSimultaneousTransmissionButton_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.ToggleSimultaneous(RadioId);
    }

    private void RetransmitClick(object sender, RoutedEventArgs e)
    {
        RadioHelper.ToggleRetransmit(RadioId);
    }

    public void OnClose()
    {
        InstructorModeViewModel?.StopInstructorMode();
    }
}