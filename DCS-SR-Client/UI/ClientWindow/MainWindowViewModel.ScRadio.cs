using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.Favourites;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Client;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: resultado de conectar al servidor y entrar en EAM en un solo paso.
public enum ScRadioConnectResult
{
    /// <summary>Conectado al servidor y dentro de EAM.</summary>
    Ok,

    /// <summary>No hay ningun servidor favorito al que conectar.</summary>
    NoFavourite,

    /// <summary>Ni el favorito ni la memoria de la sesion tienen contrasena EAM.</summary>
    MissingPassword,

    /// <summary>El servidor ha rechazado la contrasena (o no ha contestado tras enviarla).</summary>
    WrongPassword,

    /// <summary>
    ///     No se ha llegado a poder pedir EAM: sin conexion al servidor, tiempo agotado o EAM desactivado en el
    ///     servidor.
    /// </summary>
    NoResponse
}

// SC-Radio: conexion en un paso (servidor + EAM), reutilizable por el icono del overlay y por -host/-eam.
// Todo se llama desde el hilo de la interfaz (ConnectAsync toca propiedades y puede abrir dialogos).
// Los textos "SC-Radio EAM: ..." de clientlog.txt los lee el launcher: no cambiarlos sin avisar al agente launcher.
public partial class MainWindowViewModel
{
    // Contrasena de SRS_EAM_PASSWORD, guardada en memoria toda la sesion para poder reconectar. Nunca se registra.
    private string _scRadioEamPassword;
    private bool _scRadioEnvPasswordRead;
    private string _scRadioEnvPasswordServer; // servidor con el que se arranco; el unico donde vale esa contrasena

    /// <summary>
    ///     Conecta al servidor favorito (el pasado o, si es null, el favorito por defecto) y entra en EAM.
    ///     Si falta la contrasena no llega a conectar al servidor.
    /// </summary>
    public async Task<ScRadioConnectResult> ScRadioConnectAsync(ServerAddress favourite = null)
    {
        favourite ??= FavouriteServersViewModel?.DefaultServerAddress;
        if (favourite == null || string.IsNullOrWhiteSpace(favourite.Address))
        {
            Logger.Warn("SC-Radio EAM: sin favorito (no hay ningun servidor favorito al que conectar)");
            return ScRadioConnectResult.NoFavourite;
        }

        var address = favourite.Address.Trim();
        if (string.IsNullOrWhiteSpace(ScRadioResolvePassword(address, favourite)))
        {
            Logger.Warn("SC-Radio EAM: sin contrasena (ni en el favorito ni en SRS_EAM_PASSWORD)");
            return ScRadioConnectResult.MissingPassword;
        }

        // Ya conectado a otro servidor: se desconecta de ese primero.
        if (IsConnected && !ScRadioSameAddress(ServerAddress, address))
            await ScRadioDisconnectAsync();

        if (!IsConnected)
        {
            ServerAddress = address;
            await ConnectAsync();
        }

        return await ScRadioEnterEamAsync(address, favourite);
    }

    /// <summary>
    ///     Para -host=&lt;servidor&gt; -eam: el servidor ya esta conectandose (lo hace el llamador) y aqui se espera a
    ///     que acepte y se entra en EAM. La contrasena sale del favorito que coincida con la direccion.
    /// </summary>
    public Task<ScRadioConnectResult> ScRadioEnterEamAfterConnectAsync(string address)
    {
        return ScRadioEnterEamAsync(address, null);
    }

    /// <summary>Desconecta del servidor (y con ello de EAM). Equivalente al boton Desconectar.</summary>
    public async Task ScRadioDisconnectAsync()
    {
        if (IsConnected)
            await ConnectAsync(); // ConnectAsync alterna: conectado -> Stop()
    }

    private async Task<ScRadioConnectResult> ScRadioEnterEamAsync(string address, ServerAddress favourite)
    {
        var password = ScRadioResolvePassword(address, favourite);

        if (string.IsNullOrWhiteSpace(password))
        {
            Logger.Warn("SC-Radio EAM: sin contrasena (ni en el favorito ni en SRS_EAM_PASSWORD)");
            return ScRadioConnectResult.MissingPassword;
        }

        // Esperar a que el servidor acepte la conexion y mande su configuracion (EAM activado).
        // Si la conexion cae mientras se espera (IsConnected pasa a false), no tiene sentido seguir.
        for (var i = 0; i < 60 && !IsEAMAvailable && IsConnected; i++) await Task.Delay(500);
        if (!IsEAMAvailable)
        {
            Logger.Warn("SC-Radio EAM: no disponible (sin conexion al servidor o EAM desactivado en el servidor)");
            return ScRadioConnectResult.NoResponse;
        }

        var clientState = ClientStateSingleton.Instance;
        if (clientState.ExternalAWACSModeConnected) return ScRadioConnectResult.Ok;

        var watcher = new ScRadioEamReplyWatcher();
        EventBus.Instance.SubscribeOnPublishedThread(watcher);
        try
        {
            await EventBus.Instance.PublishOnBackgroundThreadAsync(new EAMConnectRequestMessage
            {
                Password = password,
                Name = EAMName
            });

            for (var i = 0; i < 20 && !clientState.ExternalAWACSModeConnected && !watcher.Rejected; i++)
                await Task.Delay(500);
        }
        finally
        {
            EventBus.Instance.Unsubscribe(watcher);
        }

        if (clientState.ExternalAWACSModeConnected)
        {
            Logger.Info($"SC-Radio EAM: conectado como {EAMName}");
            return ScRadioConnectResult.Ok;
        }

        Logger.Warn("SC-Radio EAM: no conectado (contrasena incorrecta?)");
        return ScRadioConnectResult.WrongPassword;
    }

    // Contrasena: la del favorito (el dado, o el que coincide con la direccion); si no tiene, la de la memoria
    // de la sesion (SRS_EAM_PASSWORD, que se lee una vez y se borra del entorno del proceso). La de la memoria
    // solo vale para el servidor con el que se arranco (-host=, o el favorito por defecto si fue -eam a secas):
    // en cualquier otro servidor no se envia (no se manda una contrasena a un servidor que no es el suyo).
    private string ScRadioResolvePassword(string address, ServerAddress favourite)
    {
        if (!_scRadioEnvPasswordRead)
        {
            _scRadioEnvPasswordRead = true;
            _scRadioEamPassword = Environment.GetEnvironmentVariable("SRS_EAM_PASSWORD");
            // No dejarla en el entorno de este proceso (la heredarian los programas que abra SRS).
            Environment.SetEnvironmentVariable("SRS_EAM_PASSWORD", null);

            // Servidor con el que se arranco: -host= si lo hay; si no, el favorito por defecto.
            _scRadioEnvPasswordServer = Environment.GetCommandLineArgs()
                .Where(a => a.StartsWith("-host=", StringComparison.OrdinalIgnoreCase))
                .Select(a => a.Substring("-host=".Length)).FirstOrDefault()
                ?? FavouriteServersViewModel?.DefaultServerAddress?.Address;
        }

        var password = favourite?.EAMCoalitionPassword;
        if (string.IsNullOrWhiteSpace(password))
            password = FavouriteServersViewModel?.Addresses
                .FirstOrDefault(a => ScRadioSameServer(a.Address, address))?.EAMCoalitionPassword;
        if (!string.IsNullOrWhiteSpace(password)) return password;

        return !string.IsNullOrWhiteSpace(_scRadioEnvPasswordServer)
               && ScRadioSameAddress(_scRadioEnvPasswordServer, address)
            ? _scRadioEamPassword
            : null;
    }

    // Coincidencia laxa (con o sin puerto) para buscar el favorito de un -host=.
    private static bool ScRadioSameServer(string favourite, string host)
    {
        if (string.IsNullOrWhiteSpace(favourite) || string.IsNullOrWhiteSpace(host)) return false;
        favourite = favourite.Trim();
        host = host.Trim();
        return favourite.Equals(host, StringComparison.OrdinalIgnoreCase)
               || favourite.StartsWith(host + ":", StringComparison.OrdinalIgnoreCase)
               || host.StartsWith(favourite + ":", StringComparison.OrdinalIgnoreCase);
    }

    // Igualdad estricta de direccion, con el puerto por defecto (5002) si falta.
    private static bool ScRadioSameAddress(string a, string b)
    {
        static string Norm(string s)
        {
            s = (s ?? "").Trim();
            return s.Contains(':') ? s : s + ":5002";
        }

        return Norm(a).Equals(Norm(b), StringComparison.OrdinalIgnoreCase);
    }

    // Se apunta un instante a EAMDisconnectMessage para distinguir "contrasena rechazada" de "sin respuesta".
    private sealed class ScRadioEamReplyWatcher : IHandle<EAMDisconnectMessage>
    {
        public volatile bool Rejected;

        public Task HandleAsync(EAMDisconnectMessage message, CancellationToken cancellationToken)
        {
            Rejected = true;
            return Task.CompletedTask;
        }
    }
}
