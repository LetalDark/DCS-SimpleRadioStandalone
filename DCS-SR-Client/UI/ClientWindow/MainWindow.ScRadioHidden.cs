using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: arranque con -ocultoHastaConectar (ver Utils/ScRadioStartupOptions.cs).
// La ventana principal se crea en App.OnStartup pero no se muestra nunca; aqui se decide, con el resultado de la
// conexion EAM, si se muestra SC-Radio (conectado) o se cierra sin haberse visto (cualquier otro resultado).
// Las lineas "SC-Radio EAM: ..." de cada resultado las escribe MainWindowViewModel.ScRadio.cs; aqui solo las de los
// casos que no pasan por ahi (excepcion y tiempo agotado).
public partial class MainWindow
{
    private bool _scRadioHiddenDone;
    private bool _scRadioSettingsEverVisible;
    private Timer _scRadioHiddenWatchdog;

    // Red de seguridad: si por lo que sea no hay resultado en HiddenTimeoutSeconds, SC-Radio no se queda oculto
    // para siempre (seria un proceso invisible con el microfono y los puertos cogidos).
    private void ScRadioHiddenStartWatchdog()
    {
        // Para saber si el usuario ha visto Ajustes alguna vez (ver ScRadioOnRadioPanelClosed).
        IsVisibleChanged += (_, _) => { if (IsVisible) _scRadioSettingsEverVisible = true; };

        _scRadioHiddenWatchdog = new Timer(_ =>
        {
            if (_scRadioHiddenDone) return;
            Logger.Warn($"SC-Radio EAM: no disponible (tiempo agotado: sin resultado tras {ScRadioStartupOptions.HiddenTimeoutSeconds} s)");
            LogManager.Flush();
            Environment.Exit(1);
        }, null, TimeSpan.FromSeconds(ScRadioStartupOptions.HiddenTimeoutSeconds), Timeout.InfiniteTimeSpan);
    }

    // Se llama desde el hilo de la interfaz con el resultado de ScRadioConnectAsync / ScRadioEnterEamAfterConnectAsync.
    private void ScRadioHiddenFinish(ScRadioConnectResult result)
    {
        if (!ScRadioStartupOptions.HiddenUntilConnected || _scRadioHiddenDone) return;
        _scRadioHiddenDone = true;
        _scRadioHiddenWatchdog?.Dispose();

        if (result == ScRadioConnectResult.Ok)
            ScRadioRevealAfterHiddenStart();
        else
            ScRadioCloseAfterHiddenStart($"resultado {result}");
    }

    // Una excepcion al conectar: se anota y se cierra (sin dialogo; el detalle queda en el log).
    private void ScRadioHiddenFailed(Exception ex)
    {
        if (!ScRadioStartupOptions.HiddenUntilConnected || _scRadioHiddenDone) return;
        _scRadioHiddenDone = true;
        _scRadioHiddenWatchdog?.Dispose();

        Logger.Error(ex, "SC-Radio: excepcion al conectar en el arranque oculto");
        Logger.Warn("SC-Radio EAM: no disponible (error inesperado al conectar)");
        ScRadioCloseAfterHiddenStart("excepcion");
    }

    // Deja SC-Radio como lo deja el arranque normal (panel de radios visible, esta ventana oculta como "Ajustes").
    private void ScRadioRevealAfterHiddenStart()
    {
        Logger.Info("SC-Radio: arranque oculto, conectado: se muestra SC-Radio");
        ScRadioStartupOptions.Revealed = true;

        WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        (Application.Current as App)?.ScRadioShowNotificationIcon();
        ((MainWindowViewModel)DataContext).AwacsRadioOverlayCommand.Execute(null);
    }

    private void ScRadioCloseAfterHiddenStart(string why)
    {
        Logger.Info($"SC-Radio: arranque oculto sin conexion EAM ({why}): se cierra sin haberse mostrado");

        // Si Close() no termina el proceso (hilos que lo mantengan vivo), se fuerza: no puede quedar un proceso invisible.
        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            LogManager.Flush();
            Environment.Exit(0);
        });

        ScRadioExit();
    }
}
