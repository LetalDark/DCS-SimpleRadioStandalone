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

        // Initialize images/icons
        Images.Init();

        // Initialise sounds
        Sounds.Init();

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientX).DoubleValue;
        Top = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientY).DoubleValue;

        Title = Title + " - " + UpdaterChecker.VERSION;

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

        DataContext = new MainWindowViewModel()
        {
            FavouriteServersViewModel = new FavouriteServersViewModel(new CsvFavouriteServerStore())
        };

        FavouriteServersView.DataContext = ((MainWindowViewModel)DataContext).FavouriteServersViewModel;

        // SC-Radio: al arrancar se ve el panel de radios (overlay AWACS) y esta ventana queda oculta como "Ajustes".
        // Arranca minimizada y fuera de la barra de tareas para que no parpadee antes de ocultarla.
        WindowState = WindowState.Minimized;
        ShowInTaskbar = false;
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

                        // SC-Radio: con -eam, conectar tambien el EAM al terminar de conectar al servidor.
                        if (args.Contains("-eam", StringComparer.OrdinalIgnoreCase))
                            await ScRadioAutoConnectEamAsync(context, address);
                    }
                    catch (Exception)
                    {
                        // ignored
                    }
                });

                return;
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

        bool radioWindowVisible = radioWindowX >= virtualLeft && radioWindowX <= virtualRight &&
                                  radioWindowY >= virtualTop && radioWindowY <= virtualBottom;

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
                Properties.Resources.MsgBoxNotVisibleText,
                Properties.Resources.MsgBoxNotVisible,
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
                Properties.Resources.MsgBoxNotVisibleText,
                Properties.Resources.MsgBoxNotVisible,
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
                Properties.Resources.MsgBoxNotVisibleText,
                Properties.Resources.MsgBoxNotVisible,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            Logger.Warn(
                $"AWACS overlay window outside visible area of monitors, resetting position ({awacsWindowX},{awacsWindowY}) to defaults");

            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsX, defaultOverlayX);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.AwacsY, defaultOverlayY);
        }
    }

    // ---- SC-Radio: conexion EAM automatica (-host=<servidor> -eam) ----
    // Contrasena: la del favorito de ese servidor (FavouriteServers.csv); si no la tiene,
    // la variable de entorno SRS_EAM_PASSWORD (la pone el launcher solo para este proceso).
    // Nombre: el ultimo usado. El resultado queda en clientlog.txt con el texto "SC-Radio EAM:".
    private async Task ScRadioAutoConnectEamAsync(MainWindowViewModel context, string address)
    {
        var password = context.FavouriteServersViewModel?.Addresses
            .FirstOrDefault(a => ScRadioSameServer(a.Address, address))?.EAMCoalitionPassword;
        var fromEnv = Environment.GetEnvironmentVariable("SRS_EAM_PASSWORD");
        // No dejarla en el entorno de este proceso (la heredarian los programas que abra SRS).
        Environment.SetEnvironmentVariable("SRS_EAM_PASSWORD", null);
        if (string.IsNullOrWhiteSpace(password)) password = fromEnv;

        if (string.IsNullOrWhiteSpace(password))
        {
            Logger.Warn("SC-Radio EAM: sin contrasena (ni en el favorito ni en SRS_EAM_PASSWORD)");
            return;
        }

        // Esperar a que el servidor acepte la conexion y mande su configuracion (EAM activado).
        for (var i = 0; i < 60 && !context.IsEAMAvailable; i++) await Task.Delay(500);
        if (!context.IsEAMAvailable)
        {
            Logger.Warn("SC-Radio EAM: no disponible (sin conexion al servidor o EAM desactivado en el servidor)");
            return;
        }

        var clientState = Singletons.ClientStateSingleton.Instance;
        if (clientState.ExternalAWACSModeConnected) return;

        context.EAMPassword = password;
        context.EAMConnectCommand.Execute(null);

        for (var i = 0; i < 20 && !clientState.ExternalAWACSModeConnected; i++) await Task.Delay(500);
        if (clientState.ExternalAWACSModeConnected)
            Logger.Info($"SC-Radio EAM: conectado como {context.EAMName}");
        else
            Logger.Warn("SC-Radio EAM: no conectado (contrasena incorrecta?)");
    }

    private static bool ScRadioSameServer(string favourite, string host)
    {
        if (string.IsNullOrWhiteSpace(favourite) || string.IsNullOrWhiteSpace(host)) return false;
        favourite = favourite.Trim();
        host = host.Trim();
        return favourite.Equals(host, StringComparison.OrdinalIgnoreCase)
               || favourite.StartsWith(host + ":", StringComparison.OrdinalIgnoreCase)
               || host.StartsWith(favourite + ":", StringComparison.OrdinalIgnoreCase);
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
            ShowInTaskbar = true;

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
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        // La ventana se oculto estando minimizada al arrancar: WPF cree que esta "Normal",
        // pero Windows la vuelve a mostrar minimizada. Se restaura directamente.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);

        // Traerla delante aunque este detras de otras ventanas.
        Topmost = true;
        Topmost = false;
        Activate();
    }

    // Cerrar el panel de radios (X) o "Quit" en la bandeja cierra SRS entero.
    public void ScRadioExit()
    {
        _scRadioExitRequested = true;
        Close();
    }

    // Si el panel se cierra de otra forma (atajo de teclado, cambio al overlay normal),
    // se vuelve a mostrar esta ventana para que SRS nunca quede sin ninguna ventana visible.
    public void ScRadioOnRadioPanelClosed()
    {
        if (!_scRadioExitRequested && !IsVisible) ScRadioShowSettings();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // SC-Radio: con el panel de radios abierto, cerrar "Ajustes" solo la oculta.
        if (!_scRadioExitRequested && ((MainWindowViewModel)DataContext).IsAwacsOverlayOpen)
        {
            e.Cancel = true;
            // Hide() dentro de Closing no tiene efecto; se ejecuta justo despues.
            Dispatcher.BeginInvoke(new Action(Hide));
            return;
        }

        _scRadioExitRequested = true;

        ((MainWindowViewModel)DataContext).OnClosing();

        _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientX, Left);
        _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientY, Top);

        //save window position
        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState == WindowState.Minimized &&
            _globalSettings.GetClientSettingBool(GlobalSettingsKeys.MinimiseToTray)) Hide();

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
