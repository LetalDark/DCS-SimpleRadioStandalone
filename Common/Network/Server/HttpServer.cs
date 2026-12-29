using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using NLog;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

public class HttpServer
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly ConcurrentDictionary<string, SRClientBase> _connectedClients;
    private readonly bool _enabled;
    private readonly int _port;
    private readonly ServerState _serverState;
    private readonly string _authentication;
    private readonly string _address;

    private HttpListener _listener;
    
    private static readonly string CLIENT_BAN_GUID = "/client/ban/guid";
    private static readonly string CLIENT_BAN_NAME = "/client/ban/name";
    private static readonly string CLIENT_KICK_GUID = "/client/kick/guid";
    private static readonly string CLIENT_KICK_NAME = "/client/kick/name";
    private static readonly string CLIENT_UNBAN_IP = "/client/unban/ip";
    private static readonly string CLIENTS_LIST = "/clients";
    private static readonly string BANS_LIST = "/bans";
    private static readonly string BANS_RELOAD = "/bans/reload";
    private static readonly string EAM_PASSWORDS = "/eam/passwords";
    private static readonly string API_HEADER = "X-API-KEY";

    public HttpServer(ConcurrentDictionary<string, SRClientBase> connectedClients, ServerState serverState)
    {
        _connectedClients = connectedClients;
        _serverState = serverState;
        _port = ServerSettingsStore.Instance.GetServerSetting(ServerSettingsKeys.HTTP_SERVER_PORT).IntValue;
        _enabled = ServerSettingsStore.Instance.GetServerSetting(ServerSettingsKeys.HTTP_SERVER_ENABLED).BoolValue;
        _authentication = ServerSettingsStore.Instance.GetServerSetting(ServerSettingsKeys.HTTP_SERVER_API_KEY).RawValue.Trim();
        _address = ServerSettingsStore.Instance.GetServerSetting(ServerSettingsKeys.HTTP_SERVER_ADDRESS).RawValue.Trim();
    }

    public void Start()
    {
        if (_enabled)
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add(GetListenerPrefix(_address, _port));
            _listener.Start();
            Logger.Info($"HTTP Server Started on Port: {_port}");
            // The key is a secret: it is in server.cfg (HTTP_SERVER_API_KEY), never in the log or the console
            Logger.Info($"HTTP Server Header {API_HEADER} Required (key: {ServerSettingsKeys.HTTP_SERVER_API_KEY} in server.cfg, {_authentication.Length} characters)");
            Receive();
        }
        else
        {
            Logger.Info("HTTP Server DISABLED on PORT " + _port);
        }
    }

    public static string GetListenerPrefix(string address, int port)
    {
        // HttpListener rejects 0.0.0.0; the wildcard * listens on all interfaces
        if (address == "0.0.0.0") address = "*";

        return $"http://{address}:{port}/";
    }

    public void Stop()
    {
        if (_enabled)
        {
            Logger.Info("HTTP Server Stopped on Port " + _port);
            _listener.Stop();
        }
    }

    private void Receive()
    {
        try
        {
            _listener.BeginGetContext(ListenerCallback, _listener);
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Stopped in the meantime.
            if (_listener.IsListening) Logger.Error(ex, "HTTP Server can't wait for requests");
        }
    }

    private void ListenerCallback(IAsyncResult result)
    {
        if (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = _listener.EndGetContext(result);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                // Stopping ends the wait for the next request this way. On this thread it would end the server.
                if (_listener.IsListening) Receive();
                return;
            }

            try
            {
                HandleRequest(context);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error handling HTTP Request");
                try
                {
                    context.Response.StatusCode = 500;
                }
                catch (Exception)
                {
                    // ignored
                }
            }

            try
            {
                context.Response.Close();
            }
            catch (Exception)
            {
                // ignored
            }

            Receive();
        }
    }

    private void HandleRequest(HttpListenerContext context)
    {
        Logger.Info(
            $"HTTP Request {context?.Request?.Url} {context?.Request?.HttpMethod} from {context?.Request?.RemoteEndPoint}");

        if (context.Request.Url == null)
            return;

        if (context.Request.Headers.Get(API_HEADER) != _authentication)
        {
            context.Response.StatusCode = 401;
            context.Response.StatusDescription = $"Unauthorized - Verify you've sent the Header: {API_HEADER} YOU_API_KEY correctly. The API KEY is the HTTP_SERVER_API_KEY setting in server.cfg";
            return;
        }
        
        if (context.Request.HttpMethod == "GET" && context.Request.Url != null &&
            context.Request.Url.AbsolutePath == CLIENTS_LIST)
        {
            var data = new ClientListExport
                { Clients = _connectedClients.Values, ServerVersion = UpdaterChecker.VERSION };
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions()
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver()
                {
                    Modifiers = { JsonNetworkPropertiesResolver.StripNetworkIgnored }
                },
                IncludeFields = true,
            }) + "\n";

            var output = context.Response.OutputStream;
            using (output)
            {
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                var buffer = Encoding.UTF8.GetBytes(json);
                output.Write(buffer, 0, buffer.Length);
                output.Flush();
            }
        }
        else if (context.Request.HttpMethod == "GET" && context.Request.Url.AbsolutePath == BANS_LIST)
        {
            WriteJson(context, 200, BanListExport());
        }
        else if (context.Request.HttpMethod == "POST")
        {
            if (context.Request.Url.AbsolutePath == BANS_RELOAD)
            {
                // banned.txt is read again on demand, not on every connection
                if (_serverState.ReloadBanList() >= 0)
                    WriteJson(context, 200, BanListExport());
                else
                    WriteJson(context, 500, new { Error = "Unable to read banned.txt" });
            }
            else if (context.Request.Url.AbsolutePath == EAM_PASSWORDS)
            {
                // The passwords are in the body, not in the URL: the URL is written to the log
                if (!TryReadBody(context.Request, EamPasswordChange.MaxBodyBytes, out var body))
                {
                    WriteJson(context, 400, new { Error = "Body is too large" });
                }
                else
                {
                    var result = EamPasswordChange.Apply(ServerSettingsStore.Instance, body);
                    WriteJson(context, result.StatusCode, result.Data);
                }
            }
            else if (context.Request.Url.AbsolutePath.StartsWith(CLIENT_UNBAN_IP))
            {
                var ipText = Uri.UnescapeDataString(context.Request.Url.AbsolutePath.Substring(CLIENT_UNBAN_IP.Length))
                    .Trim().Trim('/');

                if (!IPAddress.TryParse(ipText, out var ip))
                {
                    WriteJson(context, 400, new { Error = "Not a valid IP address", Ip = ipText });
                }
                else
                {
                    var result = _serverState.UnbanIp(ip);

                    if (!result.WasBanned)
                        WriteJson(context, 404, new { Error = "IP is not banned", Ip = ip.ToString() });
                    else if (!result.Persisted)
                        WriteJson(context, 500,
                            new { Error = "Unbanned in memory but banned.txt could not be updated", Ip = ip.ToString() });
                    else
                        WriteJson(context, 200, BanListExport());
                }
            }
            else if (context.Request.Url.AbsolutePath.StartsWith(CLIENT_BAN_GUID))
            {
                var clientGuid = context.Request.Url.AbsolutePath.Replace(CLIENT_BAN_GUID, "");

                if (_connectedClients.TryGetValue(clientGuid, out var client))
                    _serverState.WriteBanIP(client);
                else
                    context.Response.StatusCode = 404;
            }
            else if (context.Request.Url.AbsolutePath.StartsWith(CLIENT_BAN_NAME))
            {
                var clientName = context.Request.Url.AbsolutePath.Replace(CLIENT_BAN_NAME, "").Trim()
                    .ToLowerInvariant();

                foreach (var client in _connectedClients)
                    if (client.Value.Name.Trim().ToLowerInvariant() == clientName)
                    {
                        _serverState.WriteBanIP(client.Value);
                        context.Response.StatusCode = 200;
                        return;
                    }

                context.Response.StatusCode = 404;
            }
            else if (context.Request.Url.AbsolutePath.StartsWith(CLIENT_KICK_GUID))
            {
                var clientGuid = context.Request.Url.AbsolutePath.Replace(CLIENT_KICK_GUID, "");

                if (_connectedClients.TryGetValue(clientGuid, out var client))
                {
                    _serverState.KickClient(client);
                    context.Response.StatusCode = 200;
                }
                else
                {
                    context.Response.StatusCode = 404;
                }
            }
            else if (context.Request.Url.AbsolutePath.StartsWith(CLIENT_KICK_NAME))
            {
                var clientName = context.Request.Url.AbsolutePath.Replace(CLIENT_KICK_NAME, "").Trim()
                    .ToLowerInvariant();

                foreach (var client in _connectedClients)
                    if (client.Value.Name.Trim().ToLowerInvariant() == clientName)
                    {
                        _serverState.KickClient(client.Value);
                        context.Response.StatusCode = 200;
                        return;
                    }

                context.Response.StatusCode = 404;
            }
            else
            {
                context.Response.StatusCode = 404;
            }
        }
        else
        {
            context.Response.StatusCode = 404;
        }
    }

    private object BanListExport()
    {
        var ips = _serverState.GetBannedIps().Select(ip => ip.ToString()).OrderBy(ip => ip, StringComparer.Ordinal)
            .ToList();

        return new { Count = ips.Count, BannedIps = ips };
    }

    /// <summary>
    ///     Reads the body as UTF-8 (whatever charset the request claims) up to maxChars characters. False if it is longer
    /// </summary>
    private static bool TryReadBody(HttpListenerRequest request, int maxChars, out string body)
    {
        body = null;

        if (request.ContentLength64 > maxChars * 4L) return false;

        using var reader = new StreamReader(request.InputStream, new UTF8Encoding(false), false);
        var buffer = new char[maxChars + 1];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);

        if (read > maxChars) return false;

        body = new string(buffer, 0, read);
        return true;
    }

    private static void WriteJson(HttpListenerContext context, int statusCode, object data)
    {
        var buffer = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data) + "\n");

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var output = context.Response.OutputStream;
        using (output)
        {
            output.Write(buffer, 0, buffer.Length);
            output.Flush();
        }
    }
}