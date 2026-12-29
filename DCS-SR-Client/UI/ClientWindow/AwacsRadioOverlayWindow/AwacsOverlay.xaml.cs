using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Themes;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

/// <summary>
///     Interaction logic for RadioOverlayWindow.xaml
/// </summary>
public partial class AwaRadioOverlayWindow : Window
{
    public static bool
        AwacsActive; //when false and we're in spectator mode / not in an aircraft the other 7 radios will be disabled

    // SC-Radio: medidas de la rejilla actual (ver ScRadioApplyLayout); antes eran fijas (MinWidth / MinHeight).
    private double _aspectRatio;

    private readonly ClientStateSingleton _clientStateSingleton = ClientStateSingleton.Instance;

    private readonly GlobalSettingsStore _globalSettings = GlobalSettingsStore.Instance;

    private readonly DispatcherTimer _updateTimer;
    private readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly RadioControlGroup[] radioControlGroup = new RadioControlGroup[10];

    public AwaRadioOverlayWindow()
    {
        //load opacity before the intialising as the slider changed
        //method fires after initialisation
        //     var opacity = AppConfiguration.Instance.RadioOpacity;
        AwacsActive = true;

        InitializeComponent();
        ScRadioInitClientList();

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = _globalSettings.GetPositionSetting(GlobalSettingsKeys.AwacsX).DoubleValue;
        Top = _globalSettings.GetPositionSetting(GlobalSettingsKeys.AwacsY).DoubleValue;

        AllowsTransparency = true;
        //    Opacity = opacity;
        windowOpacitySlider.Value = Opacity;

        radioControlGroup[0] = radio1;
        radioControlGroup[1] = radio2;
        radioControlGroup[2] = radio3;
        radioControlGroup[3] = radio4;
        radioControlGroup[4] = radio5;
        radioControlGroup[5] = radio6;
        radioControlGroup[6] = radio7;
        radioControlGroup[7] = radio8;
        radioControlGroup[8] = radio9;
        radioControlGroup[9] = radio10;

        // SC-Radio: rejilla segun las radios que existen (la ultima conocida; al principio, las 10) y tamano inicial.
        // Si se cerro en vista compacta, se abre compacta (ajuste ScRadioCompactView).
        // Cada vista (completa / compacta) recuerda su posicion y su escala (ScRadioViewMemory).
        _scRadioCompact = _scRadioCompactMode.IsCompact;
        ScRadioSyncPinView();
        _scRadioViews = ScRadioLoadViews();
        var start = _scRadioViews.Start(_scRadioCompact, Left, Top, ScRadioViewMemory.DefaultScale);
        if (_scRadioCompact) ScRadioUpdateShown();
        ScRadioApplyLayout(ScRadioCurrentLayout(), true, start.Scale);
        ScRadioPlace(start.Left, start.Top);
        _scRadioViews.Remember(_scRadioCompact, Left, Top, ScRadioCurrentScale());

        // SC-Radio: se arrastra desde cualquier sitio de la ventana que no sea un control (antes solo desde lo que cuelga de
        // containerPanel con algo pintado: el fondo y el marco son de la plantilla de la ventana, fuera de containerPanel).
        MouseLeftButtonDown += WrapPanel_MouseLeftButtonDown;

        //      Top = AppConfiguration.Instance.RadioX;
        //        Left = AppConfiguration.Instance.RadioY;

        //     Width = AppConfiguration.Instance.RadioWidth;
        //      Height = AppConfiguration.Instance.RadioHeight;

        //  Window_Loaded(null, null);

        CalculateScale();

        LocationChanged += Location_Changed;

        RadioRefresh(null, null);

        //init radio refresh
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _updateTimer.Tick += RadioRefresh;
        _updateTimer.Start();

        // SC-Radio: tras cada cambio de ventana en primer plano se vuelve a poner el panel encima de las demas ventanas
        // "siempre encima" (Lossless Scaling se recoloca con retraso); sin sondeo, sin activar. Se libera en OnClosed.
        _scRadioForegroundHook = new ScRadioForegroundHook(this);

        // SC-Radio: Windows no acopla (Snap) ni maximiza el panel al llevarlo a un borde o esquina de pantalla (ver ScRadioNoSnap).
        ScRadioNoSnap.Attach(this);
    }

    private ScRadioForegroundHook _scRadioForegroundHook;

    private void Location_Changed(object sender, EventArgs e)
    {
        //   AppConfiguration.Instance.RadioX = Top;
        //  AppConfiguration.Instance.RadioY = Left;
    }

    private void RadioRefresh(object sender, EventArgs eventArgs)
    {
        // SC-Radio: sin conexion no hay radio que tener fijada
        if (!_clientStateSingleton.IsConnected && ScRadioPinState.Instance.IsPinned) ScRadioPinState.Instance.Release();

        ScRadioSyncPinView();
        ScRadioRefreshTitleBar();
        ScRadioUpdateLayout();
        ScRadioRefreshTalkingLine();

        foreach (var radio in radioControlGroup)
        {
            radio.RepaintRadioStatus();
            radio.RepaintRadioReceive();
        }

        intercom.RepaintRadioStatus();

        HandleGlobalSimultaneousTransmissionButton();

        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            if (ScRadioCanToggleSimultaneous(dcsPlayerRadioInfo))
            {
                ToggleGlobalSimultaneousTransmissionButton.IsEnabled = true;

                var avalilableRadios = 0;

                for (var i = 0; i < dcsPlayerRadioInfo.radios.Length; i++)
                    if (dcsPlayerRadioInfo.radios[i].modulation != Modulation.DISABLED)
                        avalilableRadios++;
            }
            else
            {
                ToggleGlobalSimultaneousTransmissionButton.IsEnabled = false;
                ScRadioMfd.Paint(ToggleGlobalSimultaneousTransmissionButton, Control.ForegroundProperty, Colors.White);
                ToggleGlobalSimultaneousTransmissionButton.Content = Properties.ScRadio.SimulOff;
            }
        }
    }

    private void WrapPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // SC-Radio: no arrastrar desde un control (los botones, deslizadores y cajas ya marcan el evento como atendido;
        // esto cubre lo que no lo hace: LED, texto de frecuencia, pestanas) ni desde el desplegable de la lista de nicks.
        if (e.ChangedButton != MouseButton.Left) return;
        if (!ScRadioDragZone.ShouldDrag(e.OriginalSource as DependencyObject, this)) return;

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // el boton se solto antes de empezar el arrastre
        }
    }

    // SC-Radio: el unico cierre del panel que hace el propio programa y que no cierra SC-Radio: sustituirlo por otro nuevo.
    // Esconderlo ya no lo cierra (ScRadioHidePanel): cerrar el panel es cerrar SC-Radio.
    private bool _scRadioReplaced;

    public void ScRadioCloseReplaced()
    {
        _scRadioReplaced = true;
        Close();
    }

    // SC-Radio: esconder / mostrar el panel (atajo, boton de minimizar, bandeja). No lo cierra ni abre Ajustes. Con boton
    // en la barra de tareas se minimiza (el boton lo trae de vuelta); sin el, minimizar dejaria un trozo de la ventana a
    // la vista (ver Button_Minimise), asi que se oculta y vuelve con el atajo o desde la bandeja.
    public void ScRadioHidePanel()
    {
        if (ShowInTaskbar) WindowState = WindowState.Minimized;
        else Hide();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_SHOWNOACTIVATE = 4;

    // Por defecto (atajo) el panel sale delante de todo pero sin quitarle el foco a la ventana activa (el juego); con
    // activate (bandeja) se trae al frente y se activa. Un clic en el panel lo activa como siempre.
    public void ScRadioShowPanel(bool activate = false)
    {
        if (!IsVisible)
        {
            var showActivated = ShowActivated;
            ShowActivated = activate;
            try
            {
                Show();
            }
            finally
            {
                ShowActivated = showActivated;
            }
        }

        if (WindowState == WindowState.Minimized)
        {
            if (activate) WindowState = WindowState.Normal;
            else ShowWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, SW_SHOWNOACTIVATE);
        }

        // Delante aunque este detras de otras ventanas.
        Topmost = false;
        Topmost = true;
        if (activate) Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // SC-Radio: se guarda la vista en la que se cierra (con su posicion y escala de ahora) y la otra, tal como estaba.
        ScRadioRememberCurrentView();
        ScRadioSaveViews();

        // SC-Radio: Ajustes es ventana propia del panel (Owner): se suelta antes de cerrarlo, o Windows la cerraria con el.
        (Application.Current?.MainWindow as MainWindow)?.ScRadioDetachFromPanel(this);

        base.OnClosing(e);

        AwacsActive = false;
        _updateTimer.Stop();

        foreach (var radioControlGroup in radioControlGroup)
        {
            radioControlGroup?.OnClose();

        }
    }

    private void Button_Minimise(object sender, RoutedEventArgs e)
    {
        // Minimising a window without a taskbar icon leads to the window's menu bar still showing up in the bottom of screen
        // Since controls are unusable, but a very small portion of the always-on-top window still showing, we're closing it instead, similar to toggling the overlay
        // SC-Radio: con RadioOverlayTaskbarHide ya no se cierra: se oculta (ScRadioHidePanel), porque cerrar el panel cierra
        // SC-Radio. Sin la opcion, minimiza como siempre.
        ScRadioHidePanel();
    }


    // SC-Radio: el panel de radios es la ventana principal; su X cierra SRS entero.
    private void Button_Close(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow main) main.ScRadioExit("boton X del panel");
        else Close();
    }

    // SC-Radio: boton de ajustes, alterna la ventana principal de SRS (visible -> oculta, si no -> abre).
    // SC-Radio: boton de la barra de titulo, lo mismo que el atajo (ScRadioToggleCompact guarda la posicion de cada vista).
    private void ScRadioCompactButton_Click(object sender, RoutedEventArgs e)
    {
        ScRadioToggleCompact();
    }

    private void Button_Settings(object sender, RoutedEventArgs e)
    {
        // Ajustes cerrada -> se abre; abierta pero sin ir delante -> al frente; delante -> se oculta (MainWindow.ScRadioToggleSettings).
        (Application.Current.MainWindow as MainWindow)?.ScRadioToggleSettings();
    }

    #region SC-Radio: radios visibles y tamano del overlay

    // Las radios "Sin radio" (modulacion DISABLED o fuera del array, como decide AwacsRadioControlGroup) no ocupan sitio:
    // se ocultan, las demas se recolocan en la rejilla y la ventana se encoge o crece a la medida de ScRadioOverlayLayout
    // conservando la escala (la del usuario si redimensiono; si no, la de por defecto, un 25 % sobre el tamano logico).
    // Sin conexion se usan las radios del archivo del cliente (awacs-radios-custom.json / awacs-radios.json, el que cargara al
    // conectar: ScRadioClientRadioFile), asi el tamano no cambia al conectar; sin archivo valido, y conectado pero sin datos
    // de radios vigentes, se deja la ultima rejilla conocida (antes de la primera conexion de la sesion son las 10).
    // Si el servidor impone otra lista (preset del servidor), la ventana se ajusta al conectar (ScRadioApplyLayout, anchor).
    private static bool[] ScRadioLastVisible = ScRadioOverlayLayout.AllVisible();

    private double _logicalWidth = 815; // medida logica de la rejilla aplicada (a escala 1)

    // null = no se sabe (desconectado o datos no vigentes) o ninguna radio disponible (configuracion rara: no se oculta todo)
    private bool[] ScRadioReadVisible()
    {
        var info = _clientStateSingleton.DcsPlayerRadioInfo;
        if (!_clientStateSingleton.IsConnected || info == null || !info.IsCurrent()) return null;

        var visible = new bool[ScRadioOverlayLayout.MaxRadios];
        var any = false;
        for (var i = 0; i < visible.Length; i++)
        {
            var id = i + 1; // la radio 0 es el intercom
            var radio = id < info.radios.Length ? info.radios[id] : null;
            visible[i] = radio != null && radio.modulation != Modulation.DISABLED;
            any |= visible[i];
        }

        return any ? visible : null;
    }

    // Lo que se sabe de las radios ahora: las de verdad si estan conectadas y vigentes; sin conexion, las del archivo del
    // cliente; null = no se sabe (conectado sin datos vigentes, o sin archivo valido).
    private bool[] ScRadioKnownVisible()
    {
        var real = ScRadioReadVisible();
        if (real != null) return real;
        return _clientStateSingleton.IsConnected ? null : ScRadioClientRadioFile.PredictVisible();
    }

    // Vista compacta (ver ScRadioCompactView): solo la radio seleccionada y, debajo, quien habla en las demas. El modo se
    // alterna con la accion "Compactar/descompactar panel" de Controls (ScRadioToggleCompact) y se recuerda en global.cfg.
    private readonly ScRadioCompactMode _scRadioCompactMode = new(
        () => GlobalSettingsStore.Instance.GetClientSettingBool(GlobalSettingsKeys.ScRadioCompactView),
        value => GlobalSettingsStore.Instance.SetClientSetting(GlobalSettingsKeys.ScRadioCompactView, value));

    private bool _scRadioCompact;
    private int _scRadioShownId = ScRadioCompactView.DefaultShown;
    private ScRadioOverlayLayout _scRadioApplied;

    // Existencia de cada radio (id 0..10, el 0 es el intercom) y cual esta seleccionada; null = no se sabe (desconectado).
    private bool[] ScRadioReadAvailable(out int selected)
    {
        selected = -1;
        var info = _clientStateSingleton.DcsPlayerRadioInfo;
        if (!_clientStateSingleton.IsConnected || info == null || !info.IsCurrent()) return null;

        var available = new bool[info.radios.Length];
        for (var id = 0; id < available.Length; id++)
            available[id] = info.radios[id] != null && info.radios[id].modulation != Modulation.DISABLED;
        // Compacto con una radio fijada: la que se ve puede no ser la seleccionada (ScRadioPinView); si no, es la seleccionada.
        selected = ScRadioPinView.Instance.Viewed(info.selected, available);
        return available;
    }

    // Compacto, a la vista y con una radio fijada, las teclas de radio cambian la radio que se ve y no la seleccionada. Con el
    // panel oculto o minimizado (o en vista completa) no hay vista aparte: se ve la seleccionada.
    private void ScRadioSyncPinView()
    {
        ScRadioPinView.Instance.Compact = _scRadioCompact && IsVisible && WindowState != WindowState.Minimized;
    }

    private void ScRadioUpdateShown()
    {
        var available = ScRadioReadAvailable(out var selected);
        _scRadioShownId = ScRadioCompactView.ChooseShown(selected, _scRadioShownId, available);
    }

    // Rejilla que toca ahora: la compacta de la radio mostrada, o la completa de las radios que existen (si no se sabe,
    // la ultima conocida).
    private ScRadioOverlayLayout ScRadioCurrentLayout()
    {
        return _scRadioCompact
            ? ScRadioOverlayLayout.ForCompact(_scRadioShownId)
            : new ScRadioOverlayLayout(ScRadioKnownVisible() ?? ScRadioLastVisible);
    }

    // Se llama con el temporizador de 80 ms, pero solo toca la ventana si el conjunto de radios visibles (o, en compacto,
    // la radio mostrada) cambia.
    private void ScRadioUpdateLayout()
    {
        ScRadioOverlayLayout layout;
        if (_scRadioCompact)
        {
            ScRadioUpdateShown();
            layout = ScRadioOverlayLayout.ForCompact(_scRadioShownId);
        }
        else
        {
            var visible = ScRadioKnownVisible();
            if (visible == null) return;
            layout = new ScRadioOverlayLayout(visible);
        }

        if (layout.Equals(_scRadioApplied)) return;

        ScRadioApplyLayout(layout, false, null, true);
    }

    // Alterna vista completa y compacta (accion de Controls). Cada vista vuelve a su posicion y a su escala (la primera vez
    // que se entra en una, la esquina y la escala de la que se deja).
    public void ScRadioToggleCompact()
    {
        ScRadioEndNickEdit(true);
        ScRadioClientListPopup.IsOpen = false;

        var (left, top) = ScRadioCurrentPosition();
        var scale = ScRadioCurrentScale();

        _scRadioCompact = _scRadioCompactMode.Toggle();
        ScRadioSyncPinView();
        if (_scRadioCompact) ScRadioUpdateShown();
        var target = _scRadioViews.SwitchTo(_scRadioCompact, left, top, scale);
        // La posicion final va dentro del cambio de tamano (un solo SetWindowPos): Width/Height y Left/Top por separado
        // dejaban un fotograma con la ventana nueva (grande) en la esquina de la vieja (compacta).
        var placed = ScRadioApplyLayout(ScRadioCurrentLayout(), false, target.Scale, false, (target.Left, target.Top));
        if (!placed) ScRadioPlace(target.Left, target.Top);
        ScRadioSaveViews();
        ScRadioRefreshTalkingLine();

        // Por si la ventana acaba de otro tamano al aplicarse el layout: que no quede fuera de la pantalla.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ScRadioKeepOnScreen));
    }

    // ---- posicion y escala de cada vista ----
    private readonly ScRadioViewMemory _scRadioViews;

    // Con la ventana minimizada, Width/Height valen lo de la ventana minimizada (160 x 28), no su tamano: lo que cuenta es
    // RestoreBounds. Leer Width ahi hacia que la escala bajase a 1 (la vista completa de 1018 x 281 pasaba a 815 x 225).
    private Rect ScRadioNormalBounds()
    {
        if (WindowState == WindowState.Normal) return new Rect(Left, Top, Width, Height);
        var restore = RestoreBounds;
        return restore.IsEmpty ? new Rect(Left, Top, Width, Height) : restore;
    }

    private (double Left, double Top) ScRadioCurrentPosition()
    {
        var bounds = ScRadioNormalBounds();
        return (bounds.Left, bounds.Top);
    }

    // Escala de la ventana ahora: tamano normal entre la medida logica de la rejilla aplicada (igual que la conservaba
    // ScRadioApplyLayout al cambiar de rejilla).
    private double ScRadioCurrentScale()
    {
        return ScRadioWindowResize.KeepScale(false, ScRadioNormalBounds().Width, _logicalWidth);
    }

    private void ScRadioRememberCurrentView()
    {
        var (left, top) = ScRadioCurrentPosition();
        _scRadioViews.Remember(_scRadioCompact, left, top, ScRadioCurrentScale());
    }

    // Pone la esquina de la ventana (la completa o la compacta que toque), recolocada dentro de la pantalla.
    private void ScRadioPlace(double left, double top)
    {
        var bounds = ScRadioNormalBounds();
        var (x, y) = ScRadioViewMemory.Clamp(left, top, bounds.Width, bounds.Height, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (Math.Abs(x - Left) > 0.01) Left = x;
        if (Math.Abs(y - Top) > 0.01) Top = y;
    }

    // La completa vive en AwacsX/AwacsY (como siempre); la compacta tiene sus propias claves. Vacio = nunca se guardo.
    private ScRadioViewMemory ScRadioLoadViews()
    {
        double? Read(GlobalSettingsKeys key) =>
            ScRadioViewMemory.ParseSaved(_globalSettings.GetPositionSetting(key).RawValue);

        return new ScRadioViewMemory(
            new ScRadioViewMemory.ViewSlot(Read(GlobalSettingsKeys.AwacsX), Read(GlobalSettingsKeys.AwacsY),
                Read(GlobalSettingsKeys.ScRadioNormalScale)),
            new ScRadioViewMemory.ViewSlot(Read(GlobalSettingsKeys.ScRadioCompactX),
                Read(GlobalSettingsKeys.ScRadioCompactY), Read(GlobalSettingsKeys.ScRadioCompactScale)));
    }

    private void ScRadioSaveViews()
    {
        var normal = _scRadioViews.Normal;
        if (normal.Left.HasValue && normal.Top.HasValue)
        {
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsX, normal.Left.Value);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsY, normal.Top.Value);
        }

        if (normal.Scale.HasValue)
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ScRadioNormalScale, normal.Scale.Value);

        var compact = _scRadioViews.Compact;
        if (compact.Left.HasValue && compact.Top.HasValue)
        {
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ScRadioCompactX, compact.Left.Value);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ScRadioCompactY, compact.Top.Value);
        }

        if (compact.Scale.HasValue)
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ScRadioCompactScale, compact.Scale.Value);
    }

    private void ScRadioKeepOnScreen()
    {
        if (!IsLoaded || WindowState != WindowState.Normal) return;

        var right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        var bottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        var left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(Left, right - ActualWidth));
        var top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(Top, bottom - ActualHeight));
        if (Math.Abs(left - Left) > 0.5) Left = left;
        if (Math.Abs(top - Top) > 0.5) Top = top;
    }

    // Quien habla: antena y nombres de las radios por las que se recibe ahora y que no son la mostrada ni estan al 0 %.
    // Solo en compacto y en UNA fila de alto fijo: caben todos ("FLOTAS . NAVES") o el primero que llego y "+N".
    private readonly List<int> _scRadioTalkOrder = new();
    private string _scRadioTalkKey = "";

    // Ancho logico para el texto: el de la ventana menos 6 + 6 de margen, el icono (12) y su hueco (4).
    private double ScRadioTalkingTextWidth => _logicalWidth - 12 - 12 - 4;

    private void ScRadioRefreshTalkingLine()
    {
        var radios = (ScRadioCompactView.Radio[])null;
        if (_scRadioCompact)
        {
            var info = _clientStateSingleton.DcsPlayerRadioInfo;
            if (_clientStateSingleton.IsConnected && info != null && info.IsCurrent())
            {
                radios = new ScRadioCompactView.Radio[info.radios.Length];
                for (var id = 0; id < radios.Length; id++)
                {
                    var radio = info.radios[id];
                    var name = id == 0 && string.IsNullOrWhiteSpace(radio?.name)
                        ? Properties.Resources.OverlayIntercom
                        : radio?.name;
                    radios[id] = new ScRadioCompactView.Radio(name,
                        radio != null && radio.modulation != Modulation.DISABLED,
                        _clientStateSingleton.RadioReceivingState[id]?.IsReceiving == true,
                        radio?.GetEffectiveVolume() ?? 1f); // una radio silenciada cuenta como volumen 0
                }
            }
        }

        var order = ScRadioCompactView.ArrivalOrder(_scRadioTalkOrder, ScRadioCompactView.TalkingIds(radios, _scRadioShownId));
        _scRadioTalkOrder.Clear();
        _scRadioTalkOrder.AddRange(order);

        var names = order.ConvertAll(id => ScRadioCompactView.DisplayName(radios[id], id));
        var key = ScRadioTalkingTextWidth.ToString(CultureInfo.InvariantCulture) + "|" + string.Join("|", names);
        if (key == _scRadioTalkKey) return;

        _scRadioTalkKey = key;
        var text = ScRadioCompactView.FitTalking(names, ScRadioTalkingTextWidth, ScRadioMeasureTalking);
        if (ScRadioTalkingText.Text != text) ScRadioTalkingText.Text = text;
        ScRadioTalkingLine.Visibility = text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
    }

    // Ancho de un texto con la fuente de la linea (unidades logicas: la escala de la ventana va aparte).
    private double ScRadioMeasureTalking(string text)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(ScRadioTalkingText.FontFamily, ScRadioTalkingText.FontStyle, ScRadioTalkingText.FontWeight,
                ScRadioTalkingText.FontStretch),
            ScRadioTalkingText.FontSize, Brushes.Black, 1.0);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    // anchor: el cambio de rejilla viene de los datos (otro numero de radios, otra radio en la compacta) y no de un cambio de
    // vista ni del arranque: la ventana conserva el borde de pantalla al que este pegada y no se sale de ella (ScRadioAnchor).
    // place: posicion final (esquina, en unidades logicas) de la ventana; si se da y la ventana esta visible y normal, posicion y
    // tamano finales se aplican a la vez con un solo SetWindowPos (ScRadioSetBounds) y se devuelve true. Si no se pudo
    // (oculta, minimizada, sin manejador), se devuelve false y la posicion la pone quien llama (ScRadioPlace).
    private bool ScRadioApplyLayout(ScRadioOverlayLayout layout, bool initial, double? forcedScale = null,
        bool anchor = false, (double Left, double Top)? place = null)
    {
        var oldBounds = anchor ? ScRadioNormalBounds() : Rect.Empty;
        // Escala a conservar = tamano pedido (Width, siempre valido; ActualWidth/ScaleValue valen 0 / 0.1 antes del primer
        // layout) entre el ancho logico anterior; nunca por debajo de 1 (el minimo es la medida logica). Minimizada, el
        // tamano pedido es el de RestoreBounds (ver ScRadioNormalBounds). Si la llama el cambio de vista o el arranque, la
        // escala es la que recuerda esa vista (ScRadioViewMemory), acotada a lo que cabe en la pantalla.
        var scale = forcedScale.HasValue
            ? ScRadioViewMemory.FitScale(forcedScale.Value, layout.Width, layout.Height,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)
            : ScRadioWindowResize.KeepScale(initial, ScRadioNormalBounds().Width, _logicalWidth);

        // La rejilla completa que se recuerda no cambia por pasar a compacto.
        if (!layout.IsCompact) ScRadioLastVisible = (bool[])layout.Visible.Clone();
        var touchesCompact = layout.IsCompact || (_scRadioApplied.Visible != null && _scRadioApplied.IsCompact);
        _scRadioApplied = layout;
        _logicalWidth = layout.Width;
        _aspectRatio = layout.AspectRatio;

        // Rejilla: columnas usadas iguales (reparten todo el ancho), las demas a 0; segunda fila solo si hace falta.
        for (var c = 0; c < ScRadioRadiosGrid.ColumnDefinitions.Count; c++)
            ScRadioRadiosGrid.ColumnDefinitions[c].Width =
                c < layout.Columns ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ScRadioRadiosGrid.RowDefinitions[1].Height =
            layout.Rows > 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        var order = 0;
        for (var i = 0; i < radioControlGroup.Length; i++)
        {
            var radio = radioControlGroup[i];
            if (!layout.Visible[i])
            {
                radio.Visibility = Visibility.Collapsed;
                continue;
            }

            var (row, column) = layout.CellOf(order++);
            Grid.SetRow(radio, row);
            Grid.SetColumn(radio, column);
            radio.Width = layout.RadioWidth;
            radio.Visibility = Visibility.Visible;
        }

        windowOpacitySlider.Width = layout.OpacitySliderWidth;
        ScRadioApplyCompactParts(layout);

        var targetWidth = layout.Width * scale;
        var targetHeight = layout.Height * scale;

        // Posicion y tamano finales de una vez. Subir MinWidth/MinHeight por encima del tamano actual (compacta -> completa)
        // haria que WPF agrandase la ventana al instante, en la esquina vieja; por eso, antes del SetWindowPos, los minimos
        // solo bajan (a la vez que se bajan, la ventana que se encoge no queda atrapada en el minimo viejo) y los nuevos se
        // fijan cuando la ventana ya tiene el tamano final. Mientras tanto no se corrige el aspecto (_scRadioApplyingLayout).
        var placed = false;
        if (place.HasValue)
        {
            _scRadioApplyingLayout = true;
            MinWidth = Math.Min(MinWidth, layout.Width);
            MinHeight = Math.Min(MinHeight, layout.Height);
            placed = ScRadioSetBounds(place.Value.Left, place.Value.Top, targetWidth, targetHeight);
        }

        // Primero los minimos y despues el tamano: ambos se aplican en el mismo pase de layout, y OnRenderSizeChanged
        // ya ve la proporcion nueva (si no, deshacia el ancho nuevo con el alto viejo).
        MinWidth = layout.Width;
        MinHeight = layout.Height;

        if (!placed && !ScRadioWindowResize.NeedsExactSize(Height, targetHeight, touchesCompact))
        {
            // Mismo alto que antes (p. ej. de 10 a 8 radios): el camino de siempre, igual que la 2.4.1.0-sc.8.
            Width = targetWidth;
            Height = targetHeight;
            if (anchor) ScRadioAnchor(oldBounds, new Size(targetWidth, targetHeight), true);
            return false;
        }

        // Con otro alto (de 2 filas a 1, o completa <-> compacta) Windows aplica el ancho y el alto en pasos separados, y el
        // primero llega a OnRenderSizeChanged con el otro valor aun viejo: la correccion de aspecto deshacia el cambio y la
        // ventana se quedaba con un tamano equivocado (compacta: 719x281 en vez de 400x156; 10 -> 3 radios: 1405x281 en vez
        // de 875x175, y luego con 8 radios 1405x452, el doble de lo normal). Mientras se aplica no se corrige el aspecto;
        // cuando acaba se vuelve a pedir el tamano (si no ha llegado otra rejilla entretanto).
        var seq = ++_scRadioResizeSeq;
        _scRadioApplyingLayout = true;
        Width = targetWidth;
        Height = targetHeight;
        if (anchor) ScRadioAnchor(oldBounds, new Size(targetWidth, targetHeight), false);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (seq != _scRadioResizeSeq) return;
            _scRadioApplyingLayout = false;
            Width = targetWidth;
            Height = targetHeight;
            if (anchor) ScRadioAnchor(oldBounds, ScRadioNormalBounds().Size, false);
        }));
        return placed;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    // Posicion y tamano de la ventana en UN solo SetWindowPos (sin cambiar el orden ni activarla): asi el cambio de vista no
    // pasa por un estado intermedio (tamano nuevo en la esquina vieja). Mismas unidades que Left/Top/Width/Height; la
    // posicion se recoloca dentro de la pantalla con el tamano final. La conversion a pixeles es la que hace WPF (escala del
    // sistema). Devuelve false, sin tocar nada, si la ventana no esta visible y en estado normal.
    private bool ScRadioSetBounds(double left, double top, double width, double height)
    {
        if (!IsVisible || WindowState != WindowState.Normal) return false;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return false;

        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        var sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        var (x, y) = ScRadioViewMemory.Clamp(left, top, width, height, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

        return SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(x * sx), (int)Math.Round(y * sy),
            Math.Max(1, (int)Math.Round(width * sx)), Math.Max(1, (int)Math.Round(height * sy)),
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // Coloca la ventana tras un cambio de tamano (ver ScRadioWindowAnchor): el borde de pantalla al que estaba pegada se
    // conserva y no se sale de la pantalla. oldBounds = la ventana antes del cambio. Se llama con el tamano que se pidio y,
    // una vez asentado el layout, con el que quedo (el aspecto de OnRenderSizeChanged puede corregirlo): si ya hay otro
    // cambio en marcha, el ultimo gana.
    private int _scRadioAnchorSeq;

    private void ScRadioAnchor(Rect oldBounds, Size size, bool settleLater)
    {
        if (oldBounds.IsEmpty || size.Width <= 0 || size.Height <= 0) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        var sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;

        ScRadioArea ToDip(System.Drawing.Rectangle r) => new(r.Left / sx, r.Top / sy, r.Width / sx, r.Height / sy);

        var px = new System.Drawing.Rectangle((int)Math.Round(oldBounds.Left * sx), (int)Math.Round(oldBounds.Top * sy),
            Math.Max(1, (int)Math.Round(oldBounds.Width * sx)), Math.Max(1, (int)Math.Round(oldBounds.Height * sy)));
        var screen = System.Windows.Forms.Screen.FromRectangle(px);
        var (left, top) = ScRadioWindowAnchor.Resize(
            new ScRadioArea(oldBounds.Left, oldBounds.Top, oldBounds.Width, oldBounds.Height), size.Width, size.Height,
            ToDip(screen.Bounds), ToDip(screen.WorkingArea));

        if (Math.Abs(left - Left) > 0.01) Left = left;
        if (Math.Abs(top - Top) > 0.01) Top = top;

        if (!settleLater) return;
        var seq = ++_scRadioAnchorSeq;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (seq != _scRadioAnchorSeq || _scRadioApplyingLayout) return;
            ScRadioAnchor(oldBounds, ScRadioNormalBounds().Size, false);
        }));
    }

    private int _scRadioResizeSeq;

    private bool _scRadioApplyingLayout;

    // Lo que cambia de la ventana entre completa y compacta: barra de titulo reducida (titulo, ajustes, minimizar y cerrar; sin
    // hueco, icono de conexion, estado ni nick), sin la
    // fila de abajo (opacidad y simultaneo), con la linea "Hablan en" (alto reservado) y, si la mostrada es el intercom,
    // la tira del intercom en el sitio de la tarjeta.
    private void ScRadioApplyCompactParts(ScRadioOverlayLayout layout)
    {
        var compact = layout.IsCompact;
        var intercomShown = compact && layout.CompactShownId == 0;

        // compacta: el titulo con 12 px de margen a la izquierda (el hueco de 127 es para la bandera de la vista completa)
        ScRadioTitleHole.Width = new GridLength(compact ? 12 : 127);
        ScRadioTitleStatusPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        // el boton de la barra: flechas hacia fuera (y "Vista normal") en la compacta, hacia dentro (y "Compactar") en la normal
        ScRadioCompactIconIn.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ScRadioCompactIconOut.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        ScRadioCompactButton.ToolTip = compact ? Properties.ScRadio.NormalViewTooltip : Properties.ScRadio.CompactTooltip;

        ScRadioBottomRow.Height = new GridLength(compact ? 0 : 35);
        ScRadioLineRow.Height = new GridLength(compact ? ScRadioOverlayLayout.CompactLineHeight : 0);

        windowOpacitySlider.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ToggleGlobalSimultaneousTransmissionButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        // Intercom mostrado: la tira (con el control de volumen y el numero) pasa a la fila de la tarjeta, centrada.
        ScRadioRadiosGrid.Visibility = intercomShown ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(ScRadioBottomGrid, intercomShown ? 1 : 2);
        ScRadioBottomGrid.Visibility = compact && !intercomShown ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(intercom, compact ? 3 : 1);
        intercom.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        intercom.Margin = compact ? new Thickness(0) : new Thickness(10, 0, 0, 0);
    }

    #endregion

    #region SC-Radio: barra de titulo (conexion, estado y nick)

    // Los textos salen de Properties/ScRadio.resx. El estado se repinta con el temporizador de 80 ms de RadioRefresh.
    private const int ScRadioMessageSeconds = 5;

    private bool _scRadioBusy; // conectando desde el icono
    private bool _scRadioCancelRequested; // se pulso el icono mientras conectaba: se descarta el resultado
    private bool _scRadioEditingNick;
    private string _scRadioMessage;
    private string _scRadioMessageBrushKey;
    private DateTime _scRadioMessageUntil;

    private static MainWindowViewModel ScRadioViewModel =>
        (Application.Current.MainWindow as MainWindow)?.DataContext as MainWindowViewModel;

    private void ScRadioShowMessage(string text, string brushKey = "ScMfd.AmberBrush")
    {
        _scRadioMessage = text;
        _scRadioMessageBrushKey = brushKey;
        _scRadioMessageUntil = DateTime.UtcNow.AddSeconds(ScRadioMessageSeconds);
    }

    private void ScRadioSetBrush(System.Windows.Controls.TextBlock target, string key)
    {
        if (TryFindResource(key) is Brush brush && !ReferenceEquals(target.Foreground, brush))
            target.Foreground = brush;
    }

    private void ScRadioSetText(System.Windows.Controls.TextBlock target, string text)
    {
        if (target.Text != text) target.Text = text;
    }

    private void ScRadioRefreshTitleBar()
    {
        var vm = ScRadioViewModel;
        var serverConnected = _clientStateSingleton.IsConnected;
        var wantsConnection = vm?.IsConnected == true; // el VM lo pone a true en cuanto empieza a conectar
        var inEam = _clientStateSingleton.ExternalAWACSModeConnected;
        var connecting = _scRadioBusy || (wantsConnection && !serverConnected);
        var reconnecting = vm?.ScRadioReconnecting == true; // entre un corte y la vuelta

        // Icono: verde = dentro de EAM; ambar = conectando (o conectado al servidor pero sin EAM); rojo = desconectado.
        var iconKey = inEam && !_scRadioBusy && !reconnecting ? "ScRadio.GreenBrush"
            : connecting || serverConnected || reconnecting ? "ScMfd.AmberBrush"
            : "ScMfd.RedBrush";
        if (TryFindResource(iconKey) is Brush iconBrush && !ReferenceEquals(ScRadioConnectGlyph.Foreground, iconBrush))
        {
            ScRadioConnectGlyph.Foreground = iconBrush;
            ScRadioConnectButton.BorderBrush = iconBrush;
        }

        var connectTip = wantsConnection || _scRadioBusy || reconnecting
            ? Properties.ScRadio.DisconnectTooltip
            : Properties.ScRadio.ConnectTooltip;
        if (!Equals(ScRadioConnectButton.ToolTip, connectTip)) ScRadioConnectButton.ToolTip = connectTip;

        // Estado: un mensaje (error / aviso) tapa unos segundos al texto normal.
        if (_scRadioMessage != null && DateTime.UtcNow < _scRadioMessageUntil)
        {
            ScRadioSetText(ScRadioStatusText, _scRadioMessage);
            ScRadioSetBrush(ScRadioStatusText, _scRadioMessageBrushKey);
        }
        else
        {
            _scRadioMessage = null;
            if (reconnecting)
                ScRadioSetText(ScRadioStatusText, Properties.ScRadio.StatusReconnecting);
            else if (serverConnected)
                ScRadioSetText(ScRadioStatusText,
                    Properties.ScRadio.StatusPlayers(ConnectedClientsSingleton.Instance.Total));
            else if (connecting)
                ScRadioSetText(ScRadioStatusText, Properties.ScRadio.StatusConnecting);
            else
                ScRadioSetText(ScRadioStatusText, Properties.ScRadio.StatusDisconnected);
            ScRadioSetBrush(ScRadioStatusText, "ScMfd.TextBrush");
        }

        // Lista de nicks: el texto solo es clicable con conexion al servidor y sin mensaje de error encima. Si se
        // desconecta con la lista abierta, se cierra; abierta, se mantiene al dia con este mismo temporizador.
        var listOpen = ScRadioClientListPopup.IsOpen;
        var statusClickable = serverConnected && !(_scRadioMessage != null && DateTime.UtcNow < _scRadioMessageUntil);
        if (ScRadioStatusButton.IsHitTestVisible != statusClickable) ScRadioStatusButton.IsHitTestVisible = statusClickable;
        if (listOpen && !serverConnected)
            ScRadioClientListPopup.IsOpen = false;
        else if (listOpen)
            ScRadioClientList.Update();

        // Nick: si se conecta con la caja abierta, se confirma lo escrito y se cierra.
        if (_scRadioEditingNick && (wantsConnection || serverConnected || reconnecting || _scRadioBusy))
            ScRadioEndNickEdit(true);

        if (!_scRadioEditingNick) ScRadioSetText(ScRadioNickText, _clientStateSingleton.LastSeenName);
    }

    // Icono: conecta al favorito por defecto (ScRadioConnectAsync) o desconecta. Pulsarlo mientras conecta cancela.
    // Dialogos que salen de la logica de upstream (ConnectAsync): aviso de "Mic Output y Speaker Output iguales" e
    // "IP o nombre de host no valido" (TaskDialog); no se sustituyen aqui.
    private async void ScRadioConnectButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = ScRadioViewModel;
        if (vm == null) return;

        if (_scRadioBusy || vm.IsConnected || vm.ScRadioReconnecting)
        {
            if (_scRadioBusy) _scRadioCancelRequested = true;
            try
            {
                await vm.ScRadioDisconnectAsync();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "SC-Radio: fallo al desconectar desde el overlay");
            }

            return;
        }

        _scRadioBusy = true;
        _scRadioCancelRequested = false;
        var result = ScRadioConnectResult.NoResponse;
        try
        {
            result = await vm.ScRadioConnectAsync();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "SC-Radio: fallo al conectar desde el overlay");
        }
        finally
        {
            _scRadioBusy = false;
        }

        if (_scRadioCancelRequested)
        {
            // El usuario cancelo: si aun asi llego a conectar, se deja desconectado.
            if (vm.IsConnected) await vm.ScRadioDisconnectAsync();
            return;
        }

        // Se corto a medias y la reconexion se ha hecho cargo: ni aviso ni desconectar (la pararia).
        if (vm.ScRadioReconnecting) return;

        switch (result)
        {
            case ScRadioConnectResult.Ok:
                _scRadioMessage = null;
                break;
            case ScRadioConnectResult.NoFavourite:
                ScRadioShowMessage(Properties.ScRadio.ErrorNoFavourite, "ScMfd.RedBrush");
                break;
            case ScRadioConnectResult.MissingPassword:
                // Falta la contrasena del favorito: se abre Ajustes en la pestana de servidores favoritos.
                ScRadioShowMessage(Properties.ScRadio.ErrorMissingPassword, "ScMfd.RedBrush");
                ScRadioShowFavouriteServersSettings();
                break;
            case ScRadioConnectResult.Banned:
            case ScRadioConnectResult.Kicked:
                ScRadioShowMessage(
                    result == ScRadioConnectResult.Banned
                        ? Properties.ScRadio.ErrorBanned
                        : Properties.ScRadio.ErrorKicked, "ScMfd.RedBrush");
                if (vm.IsConnected) await vm.ScRadioDisconnectAsync();
                break;
            case ScRadioConnectResult.WrongPassword:
            case ScRadioConnectResult.NoResponse:
            case ScRadioConnectResult.ServerUnreachable:
            case ScRadioConnectResult.EamUnavailable:
                ScRadioShowMessage(
                    result == ScRadioConnectResult.WrongPassword
                        ? Properties.ScRadio.ErrorWrongPassword
                        : Properties.ScRadio.ErrorNoResponse, "ScMfd.RedBrush");
                // Conectado al servidor pero sin EAM: se desconecta para no dejar el icono a medias.
                if (vm.IsConnected) await vm.ScRadioDisconnectAsync();
                // Contrasena incorrecta (p. ej. la cambiaron en el servidor): igual que cuando falta, se abre Ajustes
                // en los servidores favoritos para poner la nueva.
                if (result == ScRadioConnectResult.WrongPassword) ScRadioShowFavouriteServersSettings();
                break;
        }
    }

    // Al reconectar el servidor ha rechazado la contrasena: solo se dice en la barra (sin abrir Ajustes).
    internal void ScRadioShowPasswordRejected()
    {
        ScRadioShowMessage(Properties.ScRadio.ErrorWrongPassword, "ScMfd.RedBrush");
    }

    // Al reconectar no se ha podido abrir el audio.
    internal void ScRadioShowAudioError()
    {
        ScRadioShowMessage(Properties.ScRadio.ErrorAudio, "ScMfd.RedBrush");
    }

    // Abre Ajustes en la pestana de servidores favoritos (donde se escribe la contrasena del servidor).
    private static void ScRadioShowFavouriteServersSettings()
    {
        if (Application.Current.MainWindow is MainWindow main)
        {
            main.ScRadioShowSettings();
            main.TabControl.SelectedItem = main.FavouritesSeversTab;
        }
    }

    // Estado "Jugadores conectados: N": abre o cierra la lista de nicks (solo con conexion).
    // Con StaysOpen=False, pulsar el propio boton con la lista abierta la cierra al BAJAR el raton (clic "fuera") y el
    // Click llega al soltar: la reabriria. Popup.Closed no sirve para detectarlo (se aplaza y la reapertura lo anula),
    // asi que se mira el cambio de IsOpen: si se cerro con el boton izquierdo pulsado sobre el estado, el Click
    // siguiente se descarta.
    private bool _scRadioListClosedByStatusPress;

    private void ScRadioInitClientList()
    {
        DependencyPropertyDescriptor.FromProperty(Popup.IsOpenProperty, typeof(Popup))
            .AddValueChanged(ScRadioClientListPopup, ScRadioClientListPopup_IsOpenChanged);
        // Una pulsacion nueva sobre el estado que llega al boton no puede ser la que cerro la lista.
        ScRadioStatusButton.PreviewMouseLeftButtonDown += (_, _) => _scRadioListClosedByStatusPress = false;
    }

    private void ScRadioClientListPopup_IsOpenChanged(object sender, EventArgs e)
    {
        if (ScRadioClientListPopup.IsOpen)
        {
            _scRadioListClosedByStatusPress = false;
            return;
        }

        var overStatus = new Rect(0, 0, ScRadioStatusButton.ActualWidth, ScRadioStatusButton.ActualHeight)
            .Contains(Mouse.GetPosition(ScRadioStatusButton));
        _scRadioListClosedByStatusPress = overStatus && Mouse.LeftButton == MouseButtonState.Pressed;
    }

    private void ScRadioStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scRadioListClosedByStatusPress)
        {
            _scRadioListClosedByStatusPress = false;
            return;
        }

        if (ScRadioClientListPopup.IsOpen)
        {
            ScRadioClientListPopup.IsOpen = false;
            return;
        }

        if (!_clientStateSingleton.IsConnected) return;

        ScRadioClientList.Update();
        ScRadioClientListPopup.IsOpen = true;
    }

    // Lapiz: edita el nick (solo desconectado y sin reconectar); con la caja abierta, confirma.
    private void ScRadioNickButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scRadioEditingNick)
        {
            ScRadioEndNickEdit(true);
            return;
        }

        if (_scRadioBusy || _clientStateSingleton.IsConnected || ScRadioViewModel?.IsConnected == true
            || ScRadioViewModel?.ScRadioReconnecting == true) // entre dos intentos tampoco
        {
            ScRadioShowMessage(Properties.ScRadio.NickDisconnectToChange);
            return;
        }

        _scRadioEditingNick = true;
        ScRadioNickBox.Text = _clientStateSingleton.LastSeenName;
        ScRadioNickText.Visibility = Visibility.Collapsed;
        ScRadioNickBox.Visibility = Visibility.Visible;
        ScRadioNickGlyph.Text = ""; // marca de confirmar
        ScRadioNickButton.ToolTip = Properties.ScRadio.NickAcceptTooltip;
        Activate();
        ScRadioNickBox.Focus();
        ScRadioNickBox.SelectAll();
    }

    private void ScRadioEndNickEdit(bool accept)
    {
        if (!_scRadioEditingNick) return;
        _scRadioEditingNick = false;

        var name = ScRadioNickBox.Text?.Trim();
        if (accept && !string.IsNullOrEmpty(name) && name != _clientStateSingleton.LastSeenName)
        {
            // Mismo ajuste que la caja de EAM de la ventana principal (LastSeenName).
            var vm = ScRadioViewModel;
            if (vm != null) vm.EAMName = name;
            else _clientStateSingleton.LastSeenName = name;
        }

        ScRadioNickBox.Visibility = Visibility.Collapsed;
        ScRadioNickText.Visibility = Visibility.Visible;
        ScRadioNickGlyph.Text = ""; // lapiz
        ScRadioNickButton.ToolTip = Properties.ScRadio.NickEditTooltip;
    }

    private void ScRadioNickBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ScRadioEndNickEdit(true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ScRadioEndNickEdit(false);
            e.Handled = true;
        }
    }

    // containerPanel hace DragMove con el boton izquierdo; sin esto, hacer clic en la caja arrastraria la ventana.
    private void ScRadioNickBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        ScRadioEndNickEdit(true);
    }

    #endregion

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        ScRadioPinView.Instance.Compact = false; // SC-Radio: sin panel no hay vista aparte
        _scRadioForegroundHook?.Dispose();
        // SC-Radio: cerrar el panel cierra SC-Radio entero, salvo que lo cierre el propio programa para sustituirlo.
        var main = Application.Current.MainWindow as MainWindow;
        if (_scRadioReplaced) { }
        else main?.ScRadioOnRadioPanelClosed();
        //TODO reset the state for the radios, remove intercom mode and clear the selected intercom radios
       
        //TODO force a radio resync so it goes back to normal radio if there were entries in the instructor intercom units list
    }

    private void windowOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        Opacity = e.NewValue;
        //AppConfiguration.Instance.RadioOpacity = Opacity;
    }

    private void containerPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        //force aspect ratio
        CalculateScale();

        // SC-Radio: solo se quita lo de maximizada; minimizada (escondida con el atajo o el boton) se queda como esta aunque
        // cambie el tamano (cambio de vista, radios que aparecen o desaparecen): antes volvia a salir sola.
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
    }

    private void CalculateScale()
    {
        // SC-Radio: ancho logico de la rejilla actual (antes MinWidth fijo = 815)
        var yScale = ActualHeight / _logicalWidth;
        var xScale = ActualWidth / _logicalWidth;
        var value = Math.Max(xScale, yScale);
        ScaleValue = (double)OnCoerceScaleValue(RadioOverlayWin, value);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        // SC-Radio: ver ScRadioApplyLayout
        if (_scRadioApplyingLayout) return;

        if (sizeInfo.WidthChanged)
            Width = sizeInfo.NewSize.Height * _aspectRatio;
        else
            Height = sizeInfo.NewSize.Width / _aspectRatio;

        //  AppConfiguration.Instance.RadioWidth = Width;
        // AppConfiguration.Instance.RadioHeight = Height;
        // Console.WriteLine(this.Height +" width:"+ this.Width);
    }

    private bool ScRadioCanToggleSimultaneous(DCSPlayerRadioInfo info)
    {
        return _clientStateSingleton.IsConnected && info.IsCurrent() && info.simultaneousTransmissionControl ==
            DCSPlayerRadioInfo.SimultaneousTransmissionControl.ENABLED_INTERNAL_SRS_CONTROLS;
    }

    private void HandleGlobalSimultaneousTransmissionButton()
    {
        var dcsPlayerRadioInfo = _clientStateSingleton.DcsPlayerRadioInfo;
        if (dcsPlayerRadioInfo != null)
        {
            // SC-Radio: si no se puede alternar, sale apagado ya aqui (antes se encendia y RadioRefresh lo apagaba cada vuelta)
            var scOn = dcsPlayerRadioInfo.simultaneousTransmission && ScRadioCanToggleSimultaneous(dcsPlayerRadioInfo);
            ToggleGlobalSimultaneousTransmissionButton.Content =
                scOn ? Properties.ScRadio.SimulOn : Properties.ScRadio.SimulOff;
            ScRadioMfd.Paint(ToggleGlobalSimultaneousTransmissionButton, Control.ForegroundProperty,
                scOn ? Colors.Orange : Colors.White);

            foreach (var radio in radioControlGroup)
            {
                if (!dcsPlayerRadioInfo.simultaneousTransmission)
                    ScRadioMfd.Paint(radio.ToggleSimultaneousTransmissionButton, Control.ForegroundProperty, Colors.White);

                radio.RepaintRadioStatus();
            }
        }
    }

    private void ToggleGlobalSimultaneousTransmissionButton_Click(object sender, RoutedEventArgs e)
    {
        RadioHelper.ToggleGlobalSimultaneousTransmission();
    }

    #region ScaleValue Depdency Property //StackOverflow: http://stackoverflow.com/questions/3193339/tips-on-developing-resolution-independent-application/5000120#5000120

    public static readonly DependencyProperty ScaleValueProperty = DependencyProperty.Register("ScaleValue",
        typeof(double), typeof(AwaRadioOverlayWindow),
        new UIPropertyMetadata(1.0, OnScaleValueChanged,
            OnCoerceScaleValue));


    private static object OnCoerceScaleValue(DependencyObject o, object value)
    {
        var mainWindow = o as AwaRadioOverlayWindow;
        if (mainWindow != null)
            return mainWindow.OnCoerceScaleValue((double)value);
        return value;
    }

    private static void OnScaleValueChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var mainWindow = o as AwaRadioOverlayWindow;
        if (mainWindow != null)
            mainWindow.OnScaleValueChanged((double)e.OldValue, (double)e.NewValue);
    }

    protected virtual double OnCoerceScaleValue(double value)
    {
        if (double.IsNaN(value))
            return 1.0f;

        value = Math.Max(0.1, value);
        return value;
    }

    protected virtual void OnScaleValueChanged(double oldValue, double newValue)
    {
    }

    public double ScaleValue
    {
        get => (double)GetValue(ScaleValueProperty);
        set => SetValue(ScaleValueProperty, value);
    }

    #endregion
}