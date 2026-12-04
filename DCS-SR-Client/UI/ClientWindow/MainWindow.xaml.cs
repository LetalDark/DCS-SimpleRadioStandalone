using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Forms;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.Favourites;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.ClientSettingsControl.Model;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.Favourites;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using MahApps.Metro.Controls;
using NLog;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

/// <summary>
///     Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : MetroWindow
{
    //
    // private void InitToolTips()
    // {
    //     ExternalAWACSModePassword.ToolTip = ToolTips.ExternalAWACSModePassword;
    //     ExternalAWACSModeName.ToolTip = ToolTips.ExternalAWACSModeName;
    //     ConnectExternalAWACSMode.ToolTip = ToolTips.ExternalAWACSMode;
    // }
    //

    private readonly GlobalSettingsStore _globalSettings = GlobalSettingsStore.Instance;
    private readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public MainWindow()
    {
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

        InitializeComponent();
        // SC-Radio: tema claro/oscuro solo de esta ventana (ver ThemeHelper).
        Utils.ThemeHelper.ApplyToWindow(this);

        // Initialize images/icons
        Images.Init();

        // Initialise sounds
        Sounds.Init();

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientX).DoubleValue;
        Top = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientY).DoubleValue;

        // SC-Radio: "SC-Radio" a secas (la version va en la pestana "Acerca de"), en vez de "DCS-SRS Client - <version>".
        Title = Ciribob.DCS.SimpleRadio.Standalone.Client.Properties.ScRadio.WindowTitle;
        if (ScRadioAboutVersion != null)
            ScRadioAboutVersion.Text = Ciribob.DCS.SimpleRadio.Standalone.Client.Properties.ScRadio.AboutVersion(
            Ciribob.DCS.SimpleRadio.Standalone.Client.Properties.ScRadio.Version(UpdaterChecker.VERSION));
        ScRadioInitWindows();

        if (_globalSettings.GetClientSettingBool(GlobalSettingsKeys.StartMinimised))
        {
            Hide();
            WindowState = WindowState.Minimized;

            Logger.Info("Started DCS SRS Client " + UpdaterChecker.VERSION + " minimized");
        }
        else
        {
            Logger.Info("Started DCS SRS Client " + UpdaterChecker.VERSION);
        }

        // SC-Radio: -eamNombre=<nombre> fija el nombre EAM como si se escribiera en Ajustes (LastSeenName), antes de
        // crear el ViewModel y de conectar. Sin la opcion (o vacia) no se toca nada.
        if (ScRadioStartupOptions.EamName != null)
        {
            Singletons.ClientStateSingleton.Instance.LastSeenName =ScRadioStartupOptions.EamName;
            Logger.Info($"SC-Radio: nombre EAM fijado por -eamNombre: {ScRadioStartupOptions.EamName}");
        }

        DataContext = new MainWindowViewModel()
        {
            FavouriteServersViewModel = new FavouriteServersViewModel(new CsvFavouriteServerStore())
        };

        FavouriteServersView.DataContext = ((MainWindowViewModel)DataContext).FavouriteServersViewModel;

        // SC-Radio: al arrancar se ve el panel de radios (overlay AWACS) y esta ventana queda oculta como "Ajustes".
        // Arranca minimizada y fuera de la barra de tareas para que no parpadee antes de ocultarla.
        WindowState = WindowState.Minimized;
        ShowInTaskbar = false;
        // Con -ocultoHastaConectar esta ventana no se muestra nunca (ver MainWindow.ScRadioHidden.cs): el panel se
        // abre al conectar, y este Loaded se dispararia mas tarde, al abrir Ajustes por primera vez.
        if (ScRadioStartupOptions.HiddenUntilConnected)
            ScRadioHiddenStartWatchdog();
        else
            Loaded += ScRadioShowRadioPanelOnStartup;

        // SC-Radio: no buscar actualizaciones oficiales al arrancar. Nuestra version llega por SRS-Launcher,
        // y con la cuota de la API de GitHub agotada esta comprobacion bloqueaba la ventana ~15 minutos.
#if SCRADIO_CHECK_UPSTREAM_UPDATES
        //TODO make this a singleton with a callback to check for updates
        var updateStatus = Task.Run(async () => await UpdaterChecker.Instance.CheckForUpdateAsync(_globalSettings.GetClientSettingBool(GlobalSettingsKeys.CheckForBetaUpdates)));
        updateStatus.Wait();
        var result = updateStatus.Result;
        if (result.UpdateAvailable)
        {
            var choice = TaskDialog.ShowDialog(new()
            {
                Caption = Common.Properties.Resources.MsgBoxUpdateTitle,
                Heading = $"{Common.Properties.Resources.MsgBoxUpdate1} {result.Branch} {Common.Properties.Resources.MsgBoxUpdate2} {result.Branch} {Common.Properties.Resources.MsgBoxUpdate3}",
                Text = $"{Common.Properties.Resources.MsgBoxUpdate4}",
                Icon = TaskDialogIcon.Information,
                Buttons = { TaskDialogButton.Yes, TaskDialogButton.No, TaskDialogButton.Cancel }
            });

            if (choice == TaskDialogButton.Yes)
            {
                try
                {
                    UpdaterChecker.Instance.LaunchUpdater(result.Beta);
                }
                catch (Exception)
                {
                    TaskDialog.ShowDialog(new()
                    {
                        Caption = Common.Properties.Resources.MsgBoxUpdateFailedTitle,
                        Heading = Common.Properties.Resources.MsgBoxUpdateFailed,
                        Icon = TaskDialogIcon.Warning,
                        Buttons = { TaskDialogButton.OK }
                    });

                    Process.Start(new ProcessStartInfo(result.Url)
                        { UseShellExecute = true });
                }
            }
            else if (choice == TaskDialogButton.No)
            {
                Process.Start(new ProcessStartInfo(result.Url)
                    { UseShellExecute = true });
            }
        }
#endif


        //TODO move this
        UpdatePresetsFolderLabel();

        InitFlowDocument();

        CheckWindowVisibility();


        var args = Environment.GetCommandLineArgs();

        foreach (var arg in args)
            if (arg.StartsWith("-host="))
            {
                var address = arg.Replace("-host=", "");
                var context = ((MainWindowViewModel)DataContext);

                Application.Current.Dispatcher.InvokeAsync(async Task () =>
                {
                    await Task.Delay(2000);

                    try
                    {
                        Logger.Info($"Received -host={address} argument, connecting to {address}");
                        context.ServerAddress = address;
                        await context.ConnectAsync();

                        // SC-Radio: con -eam, conectar tambien el EAM al terminar de conectar al servidor
                        // (la logica y las lineas "SC-Radio EAM:" de clientlog.txt estan en MainWindowViewModel.ScRadio.cs).
                        if (args.Contains("-eam", StringComparer.OrdinalIgnoreCase))
                            ScRadioHiddenFinish(await context.ScRadioEnterEamAfterConnectAsync(address));
                    }
                    catch (Exception ex)
                    {
                        // ignored (con -ocultoHastaConectar, se anota y se cierra)
                        ScRadioHiddenFailed(ex);
                    }
                });

                return;
            }

        // SC-Radio: -eam sin -host conecta al servidor favorito por defecto y entra en EAM.
        if (args.Contains("-eam", StringComparer.OrdinalIgnoreCase))
        {
            var context = (MainWindowViewModel)DataContext;
            Application.Current.Dispatcher.InvokeAsync(async Task () =>
            {
                await Task.Delay(2000);

                try
                {
                    Logger.Info("Received -eam without -host, connecting to the default favourite server");
                    ScRadioHiddenFinish(await context.ScRadioConnectAsync());
                }
                catch (Exception ex)
                {
                    // ignored (con -ocultoHastaConectar, se anota y se cierra)
                    ScRadioHiddenFailed(ex);
                }
            });
        }
    }

    private void CheckWindowVisibility()
    {
        if (_globalSettings.GetClientSettingBool(GlobalSettingsKeys.DisableWindowVisibilityCheck))
        {
            Logger.Info("Window visibility check is disabled, skipping");
            return;
        }

        var mainWindowX = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientX).DoubleValue;
        var mainWindowY = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientY).DoubleValue;
        var radioWindowX = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.RadioX).DoubleValue;
        var radioWindowY = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.RadioY).DoubleValue;
        var awacsWindowX = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.AwacsX).DoubleValue;
        var awacsWindowY = (int)_globalSettings.GetPositionSetting(GlobalSettingsKeys.AwacsY).DoubleValue;

        Logger.Info($"Checking window visibility for main client window {{X={mainWindowX},Y={mainWindowY}}}");
        Logger.Info($"Checking window visibility for radio overlay {{X={radioWindowX},Y={radioWindowY}}}");
        Logger.Info($"Checking window visibility for AWACS overlay {{X={awacsWindowX},Y={awacsWindowY}}}");

        // Use WPF's virtual screen bounds so that the check runs in the same
        // DPI-independent coordinate space as the stored window positions.
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

        Logger.Info(
            $"VirtualScreen bounds for visibility check: Left={virtualLeft}, Top={virtualTop}, Right={virtualRight}, Bottom={virtualBottom}");

        bool mainWindowVisible = mainWindowX >= virtualLeft && mainWindowX <= virtualRight &&
                                 mainWindowY >= virtualTop && mainWindowY <= virtualBottom;

        // SC-Radio: el radio overlay normal no se abre nunca, asi que su posicion guardada no se comprueba (evita un aviso por una ventana invisible).
        bool radioWindowVisible = true;

        bool awacsWindowVisible = awacsWindowX >= virtualLeft && awacsWindowX <= virtualRight &&
                                  awacsWindowY >= virtualTop && awacsWindowY <= virtualBottom;

        // Use DPI-independent default positions based on virtual screen origin
        var defaultMainX = (int)(virtualLeft + 50);
        var defaultMainY = (int)(virtualTop + 50);
        var defaultOverlayX = (int)(virtualLeft + 100);
        var defaultOverlayY = (int)(virtualTop + 100);

        if (!mainWindowVisible)
        {
            MessageBox.Show(this,
                Properties.ScRadio.WindowResetText,
                Properties.ScRadio.WindowResetCaption,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            Logger.Warn(
                $"Main client window outside visible area of monitors, resetting position ({mainWindowX},{mainWindowY}) to defaults");

            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientX, defaultMainX);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientY, defaultMainY);

            Left = defaultMainX;
            Top = defaultMainY;
        }

        if (!radioWindowVisible)
        {
            MessageBox.Show(this,
                Properties.ScRadio.WindowResetText,
                Properties.ScRadio.WindowResetCaption,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            Logger.Warn(
                $"Radio overlay window outside visible area of monitors, resetting position ({radioWindowX},{radioWindowY}) to defaults");

            EventBus.Instance.PublishOnUIThreadAsync(new CloseRadioOverlayMessage());

            _globalSettings.SetPositionSetting(GlobalSettingsKeys.RadioX, defaultOverlayX);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.RadioY, defaultOverlayY);
        }

        if (!awacsWindowVisible)
        {
            MessageBox.Show(this,
                Properties.ScRadio.WindowResetText,
                Properties.ScRadio.WindowResetCaption,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            Logger.Warn(
                $"AWACS overlay window outside visible area of monitors, resetting position ({awacsWindowX},{awacsWindowY}) to defaults");

            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsX, defaultOverlayX);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsY, defaultOverlayY);
        }
    }

    // ---- SC-Radio: el panel de radios es la ventana principal y esta ventana hace de "Ajustes" ----

    private bool _scRadioExitRequested;

    private void ScRadioShowRadioPanelOnStartup(object sender, RoutedEventArgs e)
    {
        Loaded -= ScRadioShowRadioPanelOnStartup;

        // Hide() dentro de Loaded no tiene efecto (Show() aun no ha terminado); se hace justo despues.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Hide();
            WindowState = WindowState.Normal;
            // SC-Radio: Ajustes no lleva boton propio en la barra de tareas (es del panel, ver MainWindow.ScRadioWindows.cs).

            ((MainWindowViewModel)DataContext).AwacsRadioOverlayCommand.Execute(null);
        }));
    }

    // Boton de ajustes del panel de radios.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public void ScRadioShowSettings()
    {
        // Del panel (un solo icono en la barra, suben y bajan juntas) mientras el panel este a la vista; con el panel
        // minimizado u oculto no puede ser suya (Windows esconde las ventanas de un panel minimizado) y se abre suelta.
        ScRadioSetOwner(ScRadioPanelUsable(((MainWindowViewModel)DataContext).ScRadioPanel)
            ? ((MainWindowViewModel)DataContext).ScRadioPanel
            : null);

        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        // La ventana se oculto estando minimizada al arrancar: WPF cree que esta "Normal",
        // pero Windows la vuelve a mostrar minimizada. Se restaura directamente.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);

        // Traerla delante aunque este detras de otras ventanas. Con dueno ya va siempre sobre el panel.
        if (Owner == null)
        {
            Topmost = true;
            Topmost = false;
        }

        Activate();
    }

    // Bandeja ("Show" y doble clic): muestra el panel de radios (lo trae de vuelta si esta minimizado u oculto).
    public void ScRadioShowRadioPanel()
    {
        if (_scRadioExitRequested) return;
        ((MainWindowViewModel)DataContext).ScRadioShowRadioPanel();
    }

    // Cerrar el panel de radios (X) o "Quit" en la bandeja cierra SRS entero.
    // El motivo solo va a clientlog.txt ("SC-Radio: cerrando (<motivo>)"). Begin() tambien arma la salida forzada a los 5 s.
    public void ScRadioExit(string reason = "ScRadioExit")
    {
        ScRadioForcedExit.Instance.Begin(reason);
        _scRadioExitRequested = true;
        Close();
    }

    // El panel de radios es el programa: se cierre como se cierre (X, barra de tareas, Alt+F4, atajo, WM_CLOSE),
    // se cierra SC-Radio entero, incluida la ventana de Ajustes, este abierta u oculta, con o sin -ocultoHastaConectar.
    public void ScRadioOnRadioPanelClosed()
    {
        if (_scRadioExitRequested) return;

        Logger.Info("SC-Radio: panel cerrado: se cierra SC-Radio");
        // Aplazado: se llama desde OnClosed del panel y cerrar esta ventana ahi mismo, con el panel a medio cerrar, se atasca.
        Dispatcher.BeginInvoke(new Action(() => ScRadioExit("panel de radios cerrado")));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // SC-Radio: con el panel de radios vivo (visible, minimizado u oculto), cerrar "Ajustes" solo la oculta: SC-Radio
        // se cierra con la X del panel o "Quit" de la bandeja (ScRadioExit).
        if (!_scRadioExitRequested && ((MainWindowViewModel)DataContext).IsAwacsOverlayOpen)
        {
            e.Cancel = true;
            // Hide() dentro de Closing no tiene efecto; se ejecuta justo despues.
            Dispatcher.BeginInvoke(new Action(Hide));
            return;
        }

        // SC-Radio: cierre que no pasa por ScRadioExit (Ajustes cerrada sin panel, Close() externo): tambien con red de seguridad.
        ScRadioForcedExit.Instance.Begin("ventana principal cerrada");
        _scRadioExitRequested = true;

        ((MainWindowViewModel)DataContext).OnClosing();

        _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientX, Left);
        _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientY, Top);

        //save window position
        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        // SC-Radio: minimizar Ajustes sola la oculta (no tiene boton en la barra; ver ScRadioHideWhenMinimized).
        ScRadioHideWhenMinimized();

        base.OnStateChanged(e);
    }

    private void LaunchAddressTab(object sender, RoutedEventArgs e)
    {
        TabControl.SelectedItem = FavouritesSeversTab;
    }

    private void UpdatePresetsFolderLabel()
    {
        var presetsFolder = _globalSettings.GetClientSetting(GlobalSettingsKeys.LastPresetsFolder).RawValue;
        if (!string.IsNullOrWhiteSpace(presetsFolder))
        {
            PresetsFolderLabel.Content = Path.GetFileName(presetsFolder);
            PresetsFolderLabel.ToolTip = presetsFolder;
        }
        else
        {
            PresetsFolderLabel.Content = "(default)";
            PresetsFolderLabel.ToolTip = Directory.GetCurrentDirectory();
        }
    }

    private void PresetsFolderBrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var selectPresetsFolder = new FolderBrowserDialog();
        selectPresetsFolder.SelectedPath = PresetsFolderLabel.ToolTip.ToString();
        if (selectPresetsFolder.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _globalSettings.SetClientSetting(GlobalSettingsKeys.LastPresetsFolder, selectPresetsFolder.SelectedPath);
            UpdatePresetsFolderLabel();
        }
    }

    private void PresetsFolderResetButton_Click(object sender, RoutedEventArgs e)
    {
        _globalSettings.SetClientSetting(GlobalSettingsKeys.LastPresetsFolder, string.Empty);
        UpdatePresetsFolderLabel();
    }

    private void InitFlowDocument()
    {
        //make hyperlinks work
        var hyperlinks = WPFElementHelper.GetVisuals(AboutFlowDocument).OfType<Hyperlink>();
        foreach (var link in hyperlinks)
            link.RequestNavigate += (sender, args) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri)
                        { UseShellExecute = true });
                }
                catch (Exception)
                {
                    // ignored
                }

                args.Handled = true;
            };
    }
}
