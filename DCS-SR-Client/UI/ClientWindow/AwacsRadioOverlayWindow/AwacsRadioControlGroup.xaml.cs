using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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

        PresetChannelsView.GetBindingExpression(DataContextProperty)?.UpdateTarget();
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

            PresetChannelsView.IsEnabled = true;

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

    private void SetupEncryption()
    {
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;

        if (dcsPlayerRadioInfo != null && dcsPlayerRadioInfo.IsCurrent()
                                       && RadioId <= dcsPlayerRadioInfo.radios.Length - 1)
        {
            var currentRadio = dcsPlayerRadioInfo.radios[RadioId];

            EncryptionKeySpinner.Value = currentRadio.encKey;

            //update stuff
            if (currentRadio.encMode == DCSRadio.EncryptionMode.NO_ENCRYPTION
                || currentRadio.encMode == DCSRadio.EncryptionMode.ENCRYPTION_FULL
                || currentRadio.modulation == Modulation.INTERCOM)
            {
                //Disable everything
                EncryptionKeySpinner.IsEnabled = false;
                EncryptionButton.IsEnabled = false;
                EncryptionButton.Visibility = Visibility.Hidden;
                EncryptionButton.Content = Properties.ScRadio.OvEncTurnOn;

                EncryptionTab.Visibility = Visibility.Collapsed;
            }
            else if (currentRadio.encMode ==
                     DCSRadio.EncryptionMode.ENCRYPTION_COCKPIT_TOGGLE_OVERLAY_CODE)
            {
                //allow spinner
                EncryptionKeySpinner.IsEnabled = true;

                //disallow encryption toggle
                EncryptionButton.IsEnabled = false;
                EncryptionButton.Content = currentRadio.enc ? Properties.ScRadio.OvEncTurnOff : Properties.ScRadio.OvEncTurnOn;
                EncryptionButton.Visibility = Visibility.Visible;
                EncryptionTab.Visibility = Visibility.Visible;
            }
            else if (currentRadio.encMode ==
                     DCSRadio.EncryptionMode.ENCRYPTION_JUST_OVERLAY)
            {
                EncryptionKeySpinner.IsEnabled = true;
                EncryptionButton.IsEnabled = true;
                EncryptionButton.Visibility = Visibility.Visible;

                // SC-Radio: el boton muestra la accion (cifrado apagado: Encender; encendido: Apagar)
                EncryptionButton.Content = currentRadio.enc ? Properties.ScRadio.OvEncTurnOff : Properties.ScRadio.OvEncTurnOn;
                EncryptionTab.Visibility = Visibility.Visible;
            }
        }
        else
        {
            //Disable everything
            EncryptionKeySpinner.IsEnabled = false;
            EncryptionButton.IsEnabled = false;
            EncryptionButton.Visibility = Visibility.Hidden;
            EncryptionButton.Content = Properties.ScRadio.OvEncTurnOn;
            EncryptionTab.Visibility = Visibility.Collapsed;
        }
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

                // SC-Radio: la accion que toca ahora tras alternarlo (encendido: Apagar; apagado: Encender)
                EncryptionButton.Content = currentRadio.enc ? Properties.ScRadio.OvEncTurnOff : Properties.ScRadio.OvEncTurnOn;
            }
    }

    private void EncryptionKeySpinner_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (EncryptionKeySpinner?.Value != null)
            RadioHelper.SetEncryptionKey(RadioId, (byte)EncryptionKeySpinner.Value);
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