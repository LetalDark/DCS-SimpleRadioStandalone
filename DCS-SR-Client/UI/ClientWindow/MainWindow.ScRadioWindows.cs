using System;
using System.Windows;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: Ajustes (esta ventana) no tiene boton propio en la barra de tareas ni en Alt+Tab: es "propiedad" del panel de
// radios (Owner). Asi Windows las trata como un solo programa: al pulsar el icono del panel suben las dos, al minimizar
// el panel se esconden las dos y al restaurarlo vuelve solo la que estaba abierta (una Ajustes oculta con Hide() no
// reaparece). El Owner se reengancha cada vez que el panel se crea de nuevo y al abrir Ajustes.
public partial class MainWindow
{
    private AwaRadioOverlayWindow _scRadioOwnerPanel;

    // Ajustes es la ultima ventana del programa que se activo (y el programa sigue activo). Lo usa el engranaje: un
    // clic en el panel lo activa antes de llegar al boton, asi que IsActive no sirve para saber si Ajustes iba delante.
    private bool _scRadioSettingsInFront;

    private void ScRadioInitWindows()
    {
        Activated += (_, _) => _scRadioSettingsInFront = true;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) _scRadioSettingsInFront = false;
        };
        if (Application.Current != null)
            Application.Current.Deactivated += (_, _) => _scRadioSettingsInFront = false;
    }

    // El panel se ha creado (o recreado): Ajustes pasa a ser suya. Se llama desde MainWindowViewModel.CreateAwacsRadioOverlay.
    public void ScRadioAttachToPanel(AwaRadioOverlayWindow panel)
    {
        if (_scRadioOwnerPanel != null && !ReferenceEquals(_scRadioOwnerPanel, panel))
        {
            _scRadioOwnerPanel.StateChanged -= ScRadioPanelAvailable;
            _scRadioOwnerPanel.IsVisibleChanged -= ScRadioPanelVisibleChanged;
        }

        if (!ReferenceEquals(_scRadioOwnerPanel, panel))
        {
            _scRadioOwnerPanel = panel;
            panel.StateChanged += ScRadioPanelAvailable;
            panel.IsVisibleChanged += ScRadioPanelVisibleChanged;
        }

        ScRadioSetOwner(panel);
    }

    // El panel se cierra (o lo sustituyen): Ajustes se suelta antes, o Windows la destruiria con el panel.
    // Tambien al salir, con Ajustes ya cerrandose (su cierre cierra el panel): si el panel se destruye siendo aun su
    // dueno, WPF llama a Close() sobre Ajustes y salta InvalidOperationException (Window.VerifyNotClosing). Pasaba con
    // el arranque oculto (-ocultoHastaConectar): Ajustes no tiene ventana de Windows y Windows no la destruye antes.
    public void ScRadioDetachFromPanel(AwaRadioOverlayWindow panel)
    {
        if (ReferenceEquals(Owner, panel)) Owner = null;
        if (!ReferenceEquals(_scRadioOwnerPanel, panel)) return;

        panel.StateChanged -= ScRadioPanelAvailable;
        panel.IsVisibleChanged -= ScRadioPanelVisibleChanged;
        _scRadioOwnerPanel = null;
    }

    // El panel vuelve (se restaura o se muestra): si Ajustes se abrio mientras estaba escondido y quedo sin dueno, se
    // vuelve a enganchar. No la muestra ni la oculta: solo cambia de quien es.
    private void ScRadioPanelAvailable(object sender, EventArgs e)
    {
        if (sender is AwaRadioOverlayWindow panel && ScRadioPanelUsable(panel)) ScRadioSetOwner(panel);
    }

    private void ScRadioPanelVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        ScRadioPanelAvailable(sender, EventArgs.Empty);
    }

    private static bool ScRadioPanelUsable(AwaRadioOverlayWindow panel)
    {
        return panel != null && panel.IsVisible && panel.WindowState != WindowState.Minimized;
    }

    private void ScRadioSetOwner(Window owner)
    {
        if (_scRadioExitRequested || ReferenceEquals(Owner, owner)) return;
        try
        {
            Owner = owner;
        }
        catch (InvalidOperationException ex)
        {
            // El panel aun no tiene ventana de Windows o se esta cerrando: Ajustes sigue como estaba.
            Logger.Warn(ex, "SC-Radio: no se pudo enganchar Ajustes al panel");
        }
    }

    // Engranaje del panel: Ajustes oculta o minimizada -> se abre; abierta pero sin ir delante -> al frente; delante -> se oculta.
    public void ScRadioToggleSettings()
    {
        switch (ScRadioSettingsToggle.Decide(IsVisible, WindowState == WindowState.Minimized, _scRadioSettingsInFront))
        {
            case ScRadioSettingsAction.Hide:
                Hide();
                break;
            default:
                ScRadioShowSettings();
                break;
        }
    }

    // Minimizar Ajustes sola la oculta: sin boton en la barra, una ventana minimizada se quedaria como una barrita en la
    // esquina del escritorio. (Cuando se minimiza el panel, Windows esconde Ajustes por su cuenta y esto no se llama.)
    // No antes de que la ventana se haya cargado: el arranque la crea minimizada y oculta Loaded (ScRadioShowRadioPanelOnStartup).
    private void ScRadioHideWhenMinimized()
    {
        if (IsLoaded && IsVisible && WindowState == WindowState.Minimized) Hide();
    }
}
