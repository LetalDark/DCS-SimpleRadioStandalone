using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Client;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Application = System.Windows.Application;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: reconexion automatica (la logica de esperas y paradas es ScRadioReconnect). Se vuelve al mismo servidor y,
// si se estaba en EAM, con la misma contrasena; las radios las repone la memoria de radios al arrancar EAM.
// Durante un intento no hay ventanas ni pitidos, y no se escriben lineas "SC-Radio EAM:" (las lee el launcher).
public partial class MainWindowViewModel : IHandle<EAMConnectRequestMessage>, IHandle<InvalidServerVersionMessage>,
    IHandle<ScRadioIdleTimeoutMessage>
{
    private ScRadioReconnect _scRadioReconnectLogic;
    private bool _scRadioAutoAttempt; // hay un intento automatico en marcha
    private bool _scRadioAutoConnectCall; // la llamada a ConnectAsync que viene es de un intento, no del usuario
    private string _scRadioConnectAddress; // direccion de la conexion en curso
    private bool _scRadioEamWanted; // se ha pedido entrar en EAM (y no se ha rechazado ni se ha salido)
    private string _scRadioEamRequestPassword; // ultima enviada; solo en memoria, nunca se registra
    private bool _scRadioSettingsReceived; // el servidor ha contestado al SYNC
    private bool _scRadioTcpReached;
    private bool _scRadioSessionReady; // audio y sincronizacion de radios arrancados
    private (string Address, bool Eam, string Password) _scRadioReconnectTarget;

    private ScRadioReconnect ScRadioReconnectLogic => _scRadioReconnectLogic ??= new ScRadioReconnect(
        (newGuid, token) => Application.Current.Dispatcher
            .InvokeAsync(() => ScRadioReconnectAttemptAsync(newGuid, token)).Task.Unwrap(),
        line => Logger.Info($"SC-Radio reconexion: {line}"));

    /// <summary>Entre un corte y la vuelta: esperando o intentando reconectar.</summary>
    public bool ScRadioReconnecting => _scRadioReconnectLogic?.IsActive == true;

    public Task HandleAsync(EAMConnectRequestMessage message, CancellationToken cancellationToken)
    {
        ScRadioReconnectWantsEam(message.Password);
        return Task.CompletedTask;
    }

    // La conexion en curso es con EAM, aunque el servidor aun no haya dejado entrar.
    private void ScRadioReconnectWantsEam(string password)
    {
        _scRadioEamWanted = true;
        _scRadioEamRequestPassword = password;
    }

    private void ScRadioReconnectWantsNoEam()
    {
        _scRadioEamWanted = false;
    }

    public Task HandleAsync(InvalidServerVersionMessage message, CancellationToken cancellationToken)
    {
        ScRadioReconnectCancel(ScRadioReconnectStop.VersionMismatch);
        return Task.CompletedTask;
    }

    public Task HandleAsync(ScRadioIdleTimeoutMessage message, CancellationToken cancellationToken)
    {
        ScRadioReconnectCancel(ScRadioReconnectStop.IdleTimeout);
        return Task.CompletedTask;
    }

    private void ScRadioReconnectCancel(ScRadioReconnectStop reason)
    {
        _scRadioAutoAttempt = false;
        ScRadioReconnectLogic.Stop(reason);
    }

    // El audio no abre en un intento: se deja de reconectar y solo se avisa en la barra.
    private void ScRadioReconnectOnAudioError()
    {
        ScRadioReconnectLogic.Stop(ScRadioReconnectStop.AudioError);
        Stop(); // con el intento aun marcado, para que no pite
        _scRadioAutoAttempt = false;
        _awacsRadioOverlay?.ScRadioShowAudioError();
    }

    // Al principio de ConnectAsync (conectar o desconectar). Si no la llama un intento, es el usuario: se deja de
    // reconectar.
    private void ScRadioReconnectOnConnectCall()
    {
        var automatic = _scRadioAutoConnectCall;
        _scRadioAutoConnectCall = false;
        if (!automatic)
        {
            ScRadioReconnectCancel(ScRadioReconnectStop.UserAction);
            _scRadioEamWanted = false;
        }

        if (IsConnected) return;
        _scRadioConnectAddress = ScRadioAddressToConnect;
        _scRadioSettingsReceived = false;
        _scRadioTcpReached = false;
        _scRadioSessionReady = false;
    }

    // Un intento va a la direccion del corte sin tocar la caja de Ajustes (ni el ultimo servidor guardado): en ella
    // puede haber ya otro elegido.
    private string ScRadioAddressToConnect => _scRadioAutoAttempt ? _scRadioReconnectTarget.Address : ServerAddress;

    // Se elige otro servidor mientras se reconecta: el anterior ya no se quiere (ni su intento en curso).
    private void ScRadioReconnectOnAddressChosen(string address)
    {
        if (!ScRadioReconnecting || ScRadioSameAddress(address, _scRadioReconnectTarget.Address)) return;

        if (_scRadioAutoAttempt && IsConnected) Stop(); // con el intento aun marcado, para que no pite
        ScRadioReconnectCancel(ScRadioReconnectStop.UserAction);
    }

    // El servidor contesta al SYNC con sus ajustes: es cuando la conexion esta aceptada.
    private void ScRadioReconnectOnServerSettings()
    {
        if (!IsConnected || _scRadioSettingsReceived) return;
        _scRadioSettingsReceived = true;
        ScRadioReconnectLogic.SessionStarted();
    }

    // La conexion se ha cerrado sin que la cerrara el usuario (Stop() propio deja IsConnected en false antes).
    private void ScRadioReconnectOnLost()
    {
        if (ScRadioStartupOptions.StillHidden) return; // arranque oculto: la cara la da el launcher

        if (_scRadioServerNotice != null)
        {
            ScRadioReconnectCancel(_scRadioServerNotice == NetworkMessage.DisconnectReasonCode.KICKED
                ? ScRadioReconnectStop.Kicked
                : ScRadioReconnectStop.Banned);
            return;
        }

        if (!ScRadioReconnecting)
            _scRadioReconnectTarget = (_scRadioConnectAddress, _scRadioEamWanted, _scRadioEamRequestPassword);

        if (ScRadioReconnectLogic.Lost()) Logger.Warn("SC-Radio reconexion: se ha perdido la conexion");
    }

    // Un intento, en el hilo de la interfaz.
    private async Task<ScRadioReconnectResult> ScRadioReconnectAttemptAsync(bool newGuid, CancellationToken token)
    {
        if (token.IsCancellationRequested) return ScRadioReconnectResult.Unreachable;
        if (IsConnected) return ScRadioReconnectResult.Connected;

        var target = _scRadioReconnectTarget;
        var link = new ScRadioReconnectLink(this, target.Address, target.Password);
        _scRadioAutoAttempt = true;
        try
        {
            var result = await ScRadioReconnectAttempt.RunAsync(link, newGuid, target.Eam, token);

            if (result == ScRadioReconnectResult.PasswordRejected)
                _awacsRadioOverlay?.ScRadioShowPasswordRejected(); // como al conectar a mano, pero sin abrir Ajustes

            if (result == ScRadioReconnectResult.Connected &&
                _globalSettings.GetClientSettingBool(GlobalSettingsKeys.PlayConnectionSounds))
                try
                {
                    Sounds.BeepConnected.Play();
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "Failed to play connect sound");
                }

            return result;
        }
        finally
        {
            link.Close();
            // si se cancelo, ScRadioReconnectCancel ya la ha quitado (y puede haber empezado otra cosa)
            if (!token.IsCancellationRequested) _scRadioAutoAttempt = false;
        }
    }

    // Lo que un intento usa de este view model.
    private sealed class ScRadioReconnectLink : IScRadioReconnectLink
    {
        private readonly string _address;
        private readonly string _password;
        private readonly MainWindowViewModel _vm;
        private ScRadioEamReplyWatcher _watcher;

        public ScRadioReconnectLink(MainWindowViewModel vm, string address, string password)
        {
            _vm = vm;
            _address = address;
            _password = password;
        }

        public bool IsConnected => _vm.IsConnected;
        public bool TcpReached => _vm._scRadioTcpReached;
        public bool Ready => _vm._scRadioSettingsReceived && _vm._scRadioSessionReady;
        public bool EamAvailable => _vm.IsEAMAvailable;
        public bool InEam => ClientStateSingleton.Instance.ExternalAWACSModeConnected;
        public bool PasswordRejected => _watcher?.Rejected == true;

        // Se resuelve antes sin bloquear la interfaz: sin red, ConnectAsync la bloquearia.
        public async Task<bool> CanResolveAsync(CancellationToken token)
        {
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(_address.Trim().Split(':')[0], token);
                return addresses.Any(a => a.AddressFamily == AddressFamily.InterNetwork);
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException or OperationCanceledException)
            {
                return false;
            }
        }

        public async Task ConnectAsync(bool newGuid)
        {
            if (_vm.IsConnected) return;
            if (newGuid)
            {
                _vm.Logger.Warn("SC-Radio reconexion: el servidor no la acepta; se prueba con un identificador nuevo");
                ClientStateSingleton.Instance.ScRadioRenewGuid();
            }

            _vm._scRadioAutoConnectCall = true; // la direccion la pone ScRadioAddressToConnect
            await _vm.ConnectAsync();
        }

        public async Task SendPasswordAsync()
        {
            _watcher = new ScRadioEamReplyWatcher();
            EventBus.Instance.SubscribeOnPublishedThread(_watcher);
            await EventBus.Instance.PublishOnBackgroundThreadAsync(new EAMConnectRequestMessage
            {
                Password = _password,
                Name = _vm.EAMName
            });
        }

        public void Disconnect()
        {
            _vm.Stop();
        }

        public void Close()
        {
            if (_watcher != null) EventBus.Instance.Unsubscribe(_watcher);
        }
    }
}
