using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;
using Sentry;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using Application = System.Windows.Application;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client;

/// <summary>
///     Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private static Logger Logger = LogManager.GetCurrentClassLogger();
    private NotifyIcon _notifyIcon;
    private bool loggingReady;
    private Mutex SingleInstanceMutex { get; set; }

    public App()
    {
#if false
        // Useful to track down threading issues.
        if (!ThreadPool.SetMinThreads(1, 1))
        {
            Debug.Assert(false, "Unable to set min threads!");
        }

        if (!ThreadPool.SetMaxThreads(1, 1))
        {
            Debug.Assert(false, "Unable to set max threads!");
        }
#endif

        System.Windows.Forms.Application.EnableVisualStyles();

        // Common ones to use are -lang:en-us , -lang:zh , -lang:zh-cn , -lang:fr
        try
        {
            string lang = Environment.GetCommandLineArgs().FirstOrDefault(x => x.StartsWith("-lang:"))?.Substring(6);
            if (!string.IsNullOrEmpty(lang))
            {
                Logger.Warn($"Command Line Set Language Code : {lang}");
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(lang);
            }
        } catch (CultureNotFoundException e){ Logger.Error(e.Message); }
        catch { /* ignored */ }

        // SC-Radio: los hilos nuevos (tareas, temporizadores) toman el mismo idioma de interfaz que el hilo principal
        // (el de Windows o el de -lang:), para que ScRadio.resx / ScRadio.es.resx se resuelvan igual en todos.
        CultureInfo.DefaultThreadCurrentUICulture = Thread.CurrentThread.CurrentUICulture;

        // SC-Radio: los textos de Resources.resx que traduce Resources.es.resx (pestana Ajustes) salen siempre en castellano,
        // sea cual sea el idioma de Windows o -lang:. Lo que no esta en Resources.es.resx cae al ingles de Resources.resx.
        Ciribob.DCS.SimpleRadio.Standalone.Client.Properties.Resources.Culture = new CultureInfo("es");


        // SC-Radio: sin telemetria; no se inicializa Sentry para no enviar informes de fallos al proyecto upstream.
        // SentrySdk.Init("https://1b22a96cbcc34ee4b9db85c7fa3fe4e3@o414743.ingest.sentry.io/5304752");
        AppDomain.CurrentDomain.UnhandledException += UnhandledExceptionHandler;

        var location = AppDomain.CurrentDomain.BaseDirectory;
        //var location = Assembly.GetExecutingAssembly().Location;

        var dllsToValidate = new[] { "opus.dll", "speexdsp.dll" };
        foreach (var dll in dllsToValidate)
        {
            if (!File.Exists(location + "\\" + dll))
            {
                TaskDialog.ShowDialog(new TaskDialogPage
                {
                    Caption = $"Installation Error!",
                    Heading = $"You are missing the {dll}",
                    Text = $"Reinstall using the Installer and don't move the client from the installation directory!",
                    Icon = TaskDialogIcon.Error,
                    Buttons = { TaskDialogButton.OK }
                });

                Environment.Exit(1);
            }
        }

        SetupLogging();

        ListArgs();

#if !DEBUG
            if (IsClientRunning())
            {
                //check environment flag

                var args = Environment.GetCommandLineArgs();
                var allowMultiple = false;

                foreach (var arg in args)
                {
                    if (arg.Contains("-allowMultiple"))
                    {
                        //restart flag to promote to admin
                        allowMultiple = true;
                    }
                }

                if (GlobalSettingsStore.Instance.GetClientSettingBool(GlobalSettingsKeys.AllowMultipleInstances) || allowMultiple)
                {
                    Logger.Warn("Another SRS instance is already running, allowing multiple instances due to config setting");
                }
                else
                {
                    Logger.Warn("Another SRS instance is already running, preventing second instance startup");

                    // SC-Radio: con -ocultoHastaConectar no se ve nada: se avisa en el log y se sale con codigo 3. La linea
                    // puede no llegar al log (la otra instancia tiene clientlog.txt abierto): el launcher usa el codigo.
                    if (ScRadioStartupOptions.HiddenUntilConnected)
                    {
                        Logger.Warn("SC-Radio EAM: no disponible (ya hay otra instancia de SC-Radio abierta)");
                        LogManager.Flush();
                        Environment.Exit(3);
                        return;
                    }

                    TaskDialog.ShowDialog(new TaskDialogPage
                    {
                        // SC-Radio: textos propios (ScRadio.resx / ScRadio.es.resx) sin "SimpleRadio" ni "SRS".
                        Caption = Client.Properties.ScRadio.AlreadyRunningCaption,
                        Heading = Client.Properties.ScRadio.AlreadyRunningHeading,
                        Text = Client.Properties.ScRadio.AlreadyRunningText,
                        Icon = TaskDialogIcon.Error,
                        Buttons = { TaskDialogButton.OK }
                    });

                    Environment.Exit(0);
                    return;
                }
            }
#endif

        RequireAdmin();

        // SC-Radio: con -ocultoHastaConectar el icono de bandeja no sale hasta mostrar SC-Radio (ScRadioShowNotificationIcon).
        if (!ScRadioStartupOptions.HiddenUntilConnected)
            InitNotificationIcon();
    }

    // SC-Radio: lo llama MainWindow al mostrar SC-Radio tras un arranque con -ocultoHastaConectar.
    public void ScRadioShowNotificationIcon()
    {
        InitNotificationIcon();
    }

    private void ListArgs()
    {
        Logger.Info("Arguments:");
        var args = Environment.GetCommandLineArgs();
        foreach (var s in args) Logger.Info(s);
    }

    private void RequireAdmin()
    {
        var principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
        var hasAdministrativeRight = principal.IsInRole(WindowsBuiltInRole.Administrator);
        
        Logger.Info($"User running as admin: {hasAdministrativeRight}");
        if (!GlobalSettingsStore.Instance.GetClientSettingBool(GlobalSettingsKeys.RequireAdmin))
        {
            Logger.Info("Admin rights not required");
            return;
        }

        if (!hasAdministrativeRight &&
            GlobalSettingsStore.Instance.GetClientSettingBool(GlobalSettingsKeys.RequireAdmin))
        {
            Logger.Info($"Attempting to elevate to admin");

            Task.Run(async Task () =>
            {
                var location = AppDomain.CurrentDomain.BaseDirectory;

                var startInfo = new ProcessStartInfo
                {
                    UseShellExecute = true,
                    WorkingDirectory = "\"" + location + "\"",
                    FileName = "SR-ClientRadio.exe",
                    Verb = "runas",
                    Arguments = GetArgsString() + " -allowMultiple"
                };
                try
                {
                    //TODO fix process start
                    var p = Process.Start(startInfo);
                    var dispatcher = Dispatcher;
                    if (dispatcher != null)
                    {
                        //shutdown this process as another has started
                        await Dispatcher.InvokeAsync(async Task () =>
                        {
                            if (_notifyIcon != null)
                                _notifyIcon.Visible = false;

                            try
                            {
                                ClientStateSingleton.Instance.Close();
                            }
                            catch (Exception)
                            {
                                // ignored
                            }

                            Environment.Exit(0);
                        });
                    }
                    
                }
                catch (Win32Exception)
                {
                    await TaskDialog.ShowDialogAsync(new TaskDialogPage
                    {
                        Caption = Client.Properties.ScRadio.ElevateErrorCaption,
                        Heading = Client.Properties.ScRadio.ElevateErrorHeading,
                        Text = Client.Properties.ScRadio.ElevateErrorText,
                        Icon = TaskDialogIcon.Warning,
                        Buttons = { TaskDialogButton.OK }
                    });
                }
            });
        }
    }

    private string GetArgsString()
    {
        var builder = new StringBuilder();
        var args = Environment.GetCommandLineArgs();
        foreach (var s in args)
        {
            if (builder.Length > 0) builder.Append(" ");

            if (s.Contains("-cfg="))
            {
                var str = s.Replace("-cfg=", "-cfg=\"");

                builder.Append(str);
                builder.Append("\"");
            }
            else if (s.Contains("SR-ClientRadio.exe"))
            {
                ///ignore
            }
            else
            {
                builder.Append(s);
            }
        }

        return builder.ToString();
    }

    private bool IsClientRunning()
    {
        bool created;
        SingleInstanceMutex = new Mutex(true, "DCS-SimpleRadioStandalone", out created);
        return !created;
    }

    /*
     * Changes to the logging configuration in this method must be replicated in
     * this VS project's NLog.config file
     */
    private void SetupLogging()
    {
        // If there is a configuration file then this will already be set
        if (LogManager.Configuration != null)
        {
            loggingReady = true;
            return;
        }

        var config = new LoggingConfiguration();
        var fileTarget = new FileTarget
        {
            FileName = "clientlog.txt",
            ArchiveFileName = "clientlog.old.txt",
            MaxArchiveFiles = 1,
            ArchiveAboveSize = 104857600,
            Layout =
                @"${longdate} | ${logger} | ${message} ${exception:format=toString,Data:maxInnerExceptionLevel=1}"
        };

        var wrapper = new AsyncTargetWrapper(fileTarget, 5000, AsyncTargetWrapperOverflowAction.Discard);
        config.AddTarget("asyncFileTarget", wrapper);
        config.LoggingRules.Add(new LoggingRule("*", LogLevel.Info, wrapper));

        LogManager.Configuration = config;
        loggingReady = true;

        Logger = LogManager.GetCurrentClassLogger();
    }


    private void InitNotificationIcon()
    {
        if (_notifyIcon != null) return;
        var notifyIconContextMenuShow = new ToolStripMenuItem
        {
            Text = "Show"
        };
        notifyIconContextMenuShow.Click += NotifyIcon_Show;

        var notifyIconContextMenuQuit = new ToolStripMenuItem
        {
            Text = "Quit"
        };
        notifyIconContextMenuQuit.Click += NotifyIcon_Quit;

        var notifyIconContextMenu = new ContextMenuStrip();

        notifyIconContextMenu.Items.AddRange(new[] { notifyIconContextMenuShow, notifyIconContextMenuQuit });

        _notifyIcon = new NotifyIcon
        {
            Icon = Client.Properties.Resources.audio_headset,
            // SC-Radio: sin texto, el icono salia sin nombre en el area de notificacion de Windows.
            Text = "SC-Radio",
            Visible = true
        };

        _notifyIcon.ContextMenuStrip = notifyIconContextMenu;
        _notifyIcon.DoubleClick += NotifyIcon_Show;
    }

    private void NotifyIcon_Show(object sender, EventArgs args)
    {
        // SC-Radio: "Show" y el doble clic muestran el panel de radios y lo traen al frente; Ajustes solo se abre con la
        // tuerca del panel.
        if (MainWindow is UI.ClientWindow.MainWindow main)
        {
            main.ScRadioShowRadioPanel();
            return;
        }

        MainWindow?.Show();
        if (MainWindow != null) MainWindow.WindowState = WindowState.Normal;
    }

    private void NotifyIcon_Quit(object sender, EventArgs args)
    {
        // SC-Radio: "Quit" cierra SRS aunque el panel de radios este abierto.
        if (MainWindow is UI.ClientWindow.MainWindow main) main.ScRadioExit("Quit de la bandeja");
        else MainWindow?.Close();
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        // SC-Radio: el tema de MahApps ya no se aplica a la aplicacion entera (App.xaml deja Light.Blue, que es lo que
        // ve el panel AWACS); lo pone cada ventana de Ajustes con ThemeHelper.ApplyToWindow.
        base.OnStartup(e);

        // SC-Radio: antes App.xaml llevaba StartupUri="UI/ClientWindow/MainWindow.xaml", que siempre muestra la ventana.
        // Ahora se crea aqui para poder no mostrarla nunca con -ocultoHastaConectar: en ese caso MainWindow decide, con
        // el resultado de la conexion, si se muestra SC-Radio o se cierra sin haberse visto.
        var mainWindow = new UI.ClientWindow.MainWindow();
        if (!ScRadioStartupOptions.HiddenUntilConnected)
            mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // SC-Radio: huella en el log del cierre ordenado y red de seguridad si el cierre empezo por otra via (Shutdown()).
        Logger.Info("SC-Radio: OnExit");
        ScRadioForcedExit.Instance.Begin("OnExit");

        ClientStateSingleton.Instance.Close();

        if (_notifyIcon != null)
            _notifyIcon.Visible = false;
        base.OnExit(e);
    }

    private void UnhandledExceptionHandler(object sender, UnhandledExceptionEventArgs e)
    {
        if (loggingReady)
        {
            var logger = LogManager.GetCurrentClassLogger();
            logger.Error((Exception)e.ExceptionObject, "Received unhandled exception, {0}",
                e.IsTerminating ? "exiting" : "continuing");
        }
    }
}
