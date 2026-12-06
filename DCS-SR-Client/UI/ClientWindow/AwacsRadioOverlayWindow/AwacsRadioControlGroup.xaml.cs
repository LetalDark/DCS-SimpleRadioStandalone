using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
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

        var color = off ? Brushes.Red : Brushes.White;
        if (!ReferenceEquals(PowerButton.Foreground, color)) PowerButton.Foreground = color;

        var enabled = exists && ScRadioPower.CanToggle(off, RadioId, radio.modulation, info.selected,
            ScRadioPinState.Instance.PinnedId);
        if (PowerButton.IsEnabled != enabled) PowerButton.IsEnabled = enabled;

        // Una radio apagada no muestra el punto de seleccionada (oculto ocupa su sitio: nada se mueve)
        var led = off ? Visibility.Hidden : Visibility.Visible;
        if (RadioActive.Visibility != led) RadioActive.Visibility = led;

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
                        ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);
                    }
                }
                else
                {
                    ToggleSimultaneousTransmissionButton.IsEnabled = false;
                    ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);
                }
            }
            else
            {
                ToggleSimultaneousTransmissionButton.IsEnabled = false;
                ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);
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
            ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);

            ChannelTab.Visibility = Visibility.Collapsed;
        }
    }

    internal void RepaintRadioStatus()
    {
        RepaintRadioStatusCore();

        // SC-Radio: tras el repintado de siempre (que puede salir antes de tiempo): si la pestana elegida ya no existe se vuelve a
        // Radio, y las pestanas Cif. y Can. ponen sus textos
        ScRadioFixSelectedTab();
        ScRadioRefreshTab();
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
            RadioActive.Fill = new SolidColorBrush(Colors.Red);
            RadioLabel.Text = Properties.Resources.OverlayNoRadio;
            RadioFrequency.Text = Properties.ScRadio.RadioNotConnected; // SC-Radio: antes "Unknown"
            ScRadioWideStatusText(true);

            RadioMetaData.Text = "";

            RadioVolume.IsEnabled = false;

            ToggleButtons(false);

            ToggleSimultaneousTransmissionButton.IsEnabled = false;
            ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);

            //reset dragging just incase
            _dragging = false;
        }
        else
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];
            var transmitting = _clientStateSingleton.RadioSendingState;

            ScRadioWideStatusText(false);

            if (transmitting.IsSending)
            {
                if (transmitting.SendingOn == RadioId)
                    RadioActive.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#96FF6D"));
                else if (currentRadio != null && currentRadio.simul)
                    RadioActive.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4F86FF"));
            }
            else
            {
                if (RadioId == dcsPlayerRadioInfo.selected)
                    RadioActive.Fill = new SolidColorBrush(Colors.Green);
                else if (currentRadio != null && currentRadio.simul)
                    RadioActive.Fill = new SolidColorBrush(Colors.DarkBlue);
                else
                    RadioActive.Fill = new SolidColorBrush(Colors.Orange);
            }

            if (currentRadio == null || currentRadio.modulation == Modulation.DISABLED) // disabled
            {
                RadioActive.Fill = new SolidColorBrush(Colors.Red);
                RadioLabel.Text = Properties.Resources.OverlayNoRadio;
                RadioFrequency.Text = Properties.ScRadio.RadioNoRadio; // SC-Radio: conectado pero esta radio no existe o esta apagada
                ScRadioWideStatusText(true);
                RadioMetaData.Text = "";


                RadioVolume.IsEnabled = false;

                ToggleButtons(false);

                ToggleSimultaneousTransmissionButton.IsEnabled = false;
                ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);

                return;
            }

            if (currentRadio.modulation == Modulation.INTERCOM) //intercom
            {
                RadioFrequency.Text = "INT. "+RadioId;
                RadioMetaData.Text = "";
                ToggleButtons(false);
                RadioLabel.Text = "INSTR. INT. "+(RadioId);
                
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
                if (!RadioFrequency.IsFocused
                    || currentRadio.freqMode == DCSRadio.FreqMode.COCKPIT
                    || currentRadio.modulation == Modulation.DISABLED)
                    RadioFrequency.Text =
                        (currentRadio.freq / RadioCalculator.MHz).ToString("0.000",
                            CultureInfo.InvariantCulture); //make number UK / US style with decimals not commas!

                switch (currentRadio.modulation)
                {
                    case Modulation.AM:
                        RadioMetaData.Text = Properties.Resources.OverlayAM;
                        break;
                    case Modulation.FM:
                        RadioMetaData.Text = Properties.Resources.OverlayFM;
                        break;
                    case Modulation.SINCGARS:
                        RadioMetaData.Text = Properties.Resources.OverlaySG;
                        break;
                    case Modulation.HAVEQUICK:
                        RadioMetaData.Text = Properties.Resources.OverlayHQ;
                        break;
                    default:
                        RadioMetaData.Text += "";
                        break;
                }

                if (currentRadio.secFreq > 100) RadioMetaData.Text += " G";

                if (currentRadio.channel > -1) RadioMetaData.Text += " C" + currentRadio.channel;
                if (currentRadio.enc && currentRadio.encKey > 0)
                    RadioMetaData.Text += " E" + currentRadio.encKey; // ENCRYPTED

                if (currentRadio.rxOnly) RadioFrequency.Text += " RX";
            }

            RadioLabel.Text = dcsPlayerRadioInfo.radios[RadioId].name;

            // SC-Radio: una radio apagada no muestra el contador de gente sintonizada
            var count = currentRadio.scRadioOff
                ? 0
                : _clientStateSingleton.ClientsOnFreq(currentRadio.freq, currentRadio.modulation);

            if (count > 0) RadioMetaData.Text += " 👤" + count;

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
                Retransmit.Foreground = new SolidColorBrush(Colors.Red);
            else
                Retransmit.Foreground = new SolidColorBrush(Colors.White);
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
                    ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.Orange);
                else
                    ToggleSimultaneousTransmissionButton.Foreground = new SolidColorBrush(Colors.White);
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
        ScSet(ScCount, alt && !talking);
        ScDisplay.Foreground = RadioFrequency.Foreground;
        ScCount.Foreground = RadioMetaData.Foreground;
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
        if (tab != ScTab.Key && tab != ScTab.Channel) return;

        var radio = RadioHelper.GetRadio(RadioId);
        if (radio == null) return;

        var count = radio.scRadioOff
            ? 0
            : _clientStateSingleton.ClientsOnFreq(radio.freq, radio.modulation);
        ScText(ScCount, count > 0 ? "\U0001F464" + count : "");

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
        const double maxWidth = 80;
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

    private void ChannelCreate_Click(object sender, RoutedEventArgs e)
    {
        ChannelViewModel?.PresetCreateCommand.Execute(null);
    }

    // Pulsar el nombre del canal abre la rejilla (los nombres NOMBRE-N agrupados por NOMBRE, con botones de numero; si los nombres
    // no siguen ese patron, la lista de siempre). Elegir un canal cierra la rejilla.
    private Popup _scChannelPopup;

    private void ScDisplay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ScCurrentTab != ScTab.Channel || !ScStepDown.IsEnabled) return;

        e.Handled = true;

        ScRadioReloadChannels();
        if (ScChannelCount() == 0) return;

        _scChannelPopup ??= new Popup
        {
            PlacementTarget = ScDisplay,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true
        };
        _scChannelPopup.Child = ScRadioBuildChannelGrid();
        _scChannelPopup.IsOpen = true;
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
    // mientras se muestran, la frecuencia ocupa tambien el hueco de la modulacion (60 + 80 px).
    private void ScRadioWideStatusText(bool wide)
    {
        RadioFrequency.Width = wide ? 140 : 60;
        RadioMetaData.Width = wide ? 0 : 80;
    }

    internal void RepaintRadioReceive()
    {
        TransmitterName.Visibility = Visibility.Collapsed;
        RadioFrequency.Visibility = Visibility.Visible;
        RadioMetaData.Visibility = Visibility.Visible;

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo == null)
        {
            RadioFrequency.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
            RadioMetaData.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
        }
        else
        {
            var receiveState = _clientStateSingleton.RadioReceivingState[RadioId];
            //check if current

            if (receiveState == null || !receiveState.IsReceiving)
            {
                RadioFrequency.Foreground =
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
                RadioMetaData.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
            }
            else if (receiveState != null && receiveState.IsReceiving)
            {
                if (receiveState.SentBy.Length > 0)
                {
                    TransmitterName.Text = receiveState.SentBy;

                    TransmitterName.Visibility = Visibility.Visible;
                    RadioFrequency.Visibility = Visibility.Collapsed;
                    RadioMetaData.Visibility = Visibility.Collapsed;
                }

                if (receiveState.IsSecondary)
                {
                    TransmitterName.Foreground = new SolidColorBrush(Colors.Red);
                    RadioFrequency.Foreground = new SolidColorBrush(Colors.Red);
                    RadioMetaData.Foreground = new SolidColorBrush(Colors.Red);
                }
                else
                {
                    TransmitterName.Foreground = new SolidColorBrush(Colors.White);
                    RadioFrequency.Foreground = new SolidColorBrush(Colors.White);
                    RadioMetaData.Foreground = new SolidColorBrush(Colors.White);
                }
            }
            else
            {
                RadioFrequency.Foreground =
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
                RadioMetaData.Foreground =
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FF00"));
            }
        }

        // SC-Radio: en Cif. y Can. el display ocupa el sitio de la frecuencia y la modulacion
        ScRadioApplyTab();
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