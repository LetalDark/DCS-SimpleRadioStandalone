using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using NLog;
using LogManager = NLog.LogManager;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

public class ServerState : IHandle<StartServerMessage>, IHandle<StopServerMessage>, IHandle<KickClientMessage>,
    IHandle<BanClientMessage>
{
    private static readonly string DEFAULT_CLIENT_EXPORT_FILE = "clients-list.json";

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly BannedIpList _bannedIps = new();

    private readonly object _banFileLock = new();

    private readonly ConcurrentDictionary<string, SRClientBase> _connectedClients =
        new();

    private readonly IEventAggregator _eventAggregator;
    private UDPVoiceRouter _serverListener;
    private ServerSync _serverSync;
    private volatile bool _stop = true;
    private HttpServer _httpServer;

    public ServerState(IEventAggregator eventAggregator)
    {
        _eventAggregator = eventAggregator;
        _eventAggregator.SubscribeOnPublishedThread(this);

        StartServer();
    }


    public async Task HandleAsync(BanClientMessage message, CancellationToken cancellationToken)
    {
        await Task.Run(() =>
        {
            WriteBanIP(message.Client);
            KickClient(message.Client);
        });
    }

    public async Task HandleAsync(KickClientMessage message, CancellationToken cancellationToken)
    {
        await Task.Run(() =>
        {
            var client = message.Client;
            KickClient(client);
        });
    }

    public async Task HandleAsync(StartServerMessage message, CancellationToken cancellationToken)
    {
        await Task.Run(() =>
        {
            StartServer();
            _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                new List<SRClientBase>(_connectedClients.Values)));
        });
    }

    public async Task HandleAsync(StopServerMessage message, CancellationToken cancellationToken)
    {
        await Task.Run(() =>
        {
            StopServer();
            _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(false,
                new List<SRClientBase>(_connectedClients.Values)));
        });
    }


    private static string GetCurrentDirectory()
    {
        //To get the location the assembly normally resides on disk or the install directory
        var currentPath = AppContext.BaseDirectory;

        //once you have the path you get the directory with:
        var currentDirectory = Path.GetDirectoryName(currentPath);

        if (currentDirectory.StartsWith("file:\\")) currentDirectory = currentDirectory.Replace("file:\\", "");

        return currentDirectory;
    }

    private void StartServer()
    {
        if (_serverListener == null)
        {
            PopulateBanList();
            _stop = false;
            _serverListener = new UDPVoiceRouter(_connectedClients, _eventAggregator);
            Task.Run(_serverListener.Listen);

            _serverSync = new ServerSync(_connectedClients, _bannedIps, _eventAggregator);
            Task.Run(_serverSync.StartListeningAsync);

            StartExport();

            StartHttpServer();
        }
    }

    private void StartHttpServer()
    {
        _httpServer = new HttpServer(_connectedClients, this);
        _httpServer.Start();
    }

    public void StopServer()
    {
        if (_serverListener != null)
        {
            _stop = true;
            _serverSync.RequestStop();
            _serverSync = null;
            _serverListener.RequestStop();
            _serverListener = null;
            _httpServer?.Stop();
        }
    }

    /// <summary>
    ///     Writes the client list export. Whatever goes wrong is returned, never thrown: the export loop has to live to
    ///     try again (the list changes under it, and the file may be locked or not writable).
    /// </summary>
    internal static async Task<Exception> WriteClientList(ICollection<SRClientBase> clients, string path)
    {
        try
        {
            var data = new ClientListExport { Clients = clients, ServerVersion = UpdaterChecker.VERSION };
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions()
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver()
                {
                    Modifiers = { JsonNetworkPropertiesResolver.StripNetworkIgnored }
                },
                IncludeFields = true,
            }) + "\n";
            await File.WriteAllTextAsync(path, json, new UTF8Encoding(false, true));
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    private void StartExport()
    {
        _stop = false;

        var exportFilePath = ServerSettingsStore.Instance.GetServerSetting(ServerSettingsKeys.CLIENT_EXPORT_FILE_PATH)
            .StringValue;
        if (string.IsNullOrWhiteSpace(exportFilePath) || exportFilePath == DEFAULT_CLIENT_EXPORT_FILE)
            // Make sure we're using a full file path in case we're falling back to default values
            exportFilePath = Path.Combine(GetCurrentDirectory(), DEFAULT_CLIENT_EXPORT_FILE);
        else
            // Normalize file path read from config to ensure properly escaped local path
            exportFilePath = NormalizePath(exportFilePath);

        var exportFileDirectory = Path.GetDirectoryName(exportFilePath);

        if (!Directory.Exists(exportFileDirectory))
        {
            Logger.Warn($"Client export directory \"{exportFileDirectory}\" does not exist, trying to create it");

            try
            {
                Directory.CreateDirectory(exportFileDirectory);
            }
            catch (Exception ex)
            {
                Logger.Error(ex,
                    $"Failed to create client export directory \"{exportFileDirectory}\", falling back to default path");

                // Failed to create desired client export directory, fall back to default path in current application directory
                exportFilePath = NormalizePath(Path.Combine(GetCurrentDirectory(), DEFAULT_CLIENT_EXPORT_FILE));
            }
        }

        Task.Run(async Task () =>
        {
            var failing = false;
            while (!_stop)
            {
                if (ServerSettingsStore.Instance.GetGeneralSetting(ServerSettingsKeys.CLIENT_EXPORT_ENABLED).BoolValue)
                {
                    var error = await WriteClientList(_connectedClients.Values, exportFilePath);
                    // once, not every five seconds for as long as it lasts
                    if (error != null && !failing) Logger.Error(error, "Unable to write the client list export");
                    failing = error != null;
                }

                await Task.Delay(5000);
            }
        });

        Task.Run(async Task () =>
        {
            using (var udpSocket = new UdpClient())
            {
                while (!_stop)
                {
                    try
                    {
                        if (ServerSettingsStore.Instance.GetGeneralSetting(ServerSettingsKeys.LOTATC_EXPORT_ENABLED)
                            .BoolValue)
                        {
                            var host = new IPEndPoint(
                                IPAddress.Parse(ServerSettingsStore.Instance
                                    .GetGeneralSetting(ServerSettingsKeys.LOTATC_EXPORT_IP).StringValue),
                                ServerSettingsStore.Instance.GetGeneralSetting(ServerSettingsKeys.LOTATC_EXPORT_PORT)
                                    .IntValue);

                            var data = new ClientListExport
                                { ServerVersion = UpdaterChecker.VERSION, Clients = new List<SRClientBase>() };

                            var firstSeatDict = new Dictionary<uint, SRClientBase>();
                            var secondSeatDict = new Dictionary<uint, SRClientBase>();

                            foreach (var srClient in _connectedClients.Values)
                                if (srClient.RadioInfo?.iff != null)
                                {
                                    var newClient = new SRClientBase
                                    {
                                        ClientGuid = srClient.ClientGuid,
                                        RadioInfo = new PlayerRadioInfoBase
                                        {
                                            radios = null,
                                            unitId = srClient.RadioInfo.unitId,
                                            iff = srClient.RadioInfo.iff.Copy(),
                                            unit = srClient.RadioInfo.unit
                                        },
                                        Coalition = srClient.Coalition,
                                        Name = srClient.Name,
                                        LatLngPosition = srClient?.LatLngPosition,
                                        Seat = srClient.Seat,
                                        AllowRecord = srClient.AllowRecord,
                                        Gateway = srClient.Gateway,
                                        DISEntityId = srClient.DISEntityId
                                    };

                                    //reset and hide anything if the IFF is off
                                    if (newClient.RadioInfo.iff.status == Transponder.IFFStatus.OFF)
                                        newClient.RadioInfo.iff = new Transponder();

                                    data.Clients.Add(newClient);

                                    //will need to be expanded as more aircraft have more seats and transponder controls
                                    if (newClient.Seat == 0)
                                        firstSeatDict[newClient.RadioInfo.unitId] = newClient;
                                    else
                                        secondSeatDict[newClient.RadioInfo.unitId] = newClient;
                                }

                            //now look for other seats and handle the logic
                            foreach (var secondSeatPair in secondSeatDict)
                            {
                                SRClientBase firstSeat = null;

                                firstSeatDict.TryGetValue(secondSeatPair.Key, out firstSeat);
                                //copy second seat 
                                if (firstSeat != null)
                                {
                                    //F-14 has RIO IFF Control so use the second seat IFF
                                    if (firstSeat.RadioInfo.unit.StartsWith("F-14"))
                                        //copy second to first
                                        firstSeat.RadioInfo.iff = secondSeatPair.Value.RadioInfo.iff;
                                    else
                                        //copy first to second
                                        secondSeatPair.Value.RadioInfo.iff = firstSeat.RadioInfo.iff;
                                }
                            }

                            var byteData =
                                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data,
                                    new JsonSerializerOptions()
                                    {
                                        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
                                        {
                                            Modifiers = { JsonNetworkPropertiesResolver.StripNetworkIgnored }
                                        },
                                        IncludeFields = true,
                                    }) + "\n");

                            await udpSocket.SendAsync(byteData, byteData.Length, host);
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Error(e, "Exception Sending LotATC Client Info");
                    }

                    //every 2s
                    await Task.Delay(2000);
                }

                try
                {
                    udpSocket.Close();
                }
                catch (Exception e)
                {
                    Logger.Error(e, "Exception stoping LotATC Client Info");
                }
            }
        });
    }

    private static string GetBanFilePath()
    {
        return Path.Combine(GetCurrentDirectory(), "banned.txt");
    }

    private void PopulateBanList()
    {
        ReloadBanList();
    }

    public List<IPAddress> GetBannedIps()
    {
        return _bannedIps.Snapshot();
    }

    /// <summary>
    ///     Reads banned.txt again and replaces the banned IPs held in memory with its content.
    ///     Connected clients whose IP is now banned are kicked.
    ///     Returns the number of banned IPs, or -1 if the file could not be read (the list in memory is left as it was).
    /// </summary>
    public int ReloadBanList()
    {
        try
        {
            lock (_banFileLock)
            {
                var ips = new List<IPAddress>();
                var path = GetBanFilePath();

                if (File.Exists(path))
                {
                    foreach (var line in File.ReadAllLines(path))
                        if (IPAddress.TryParse(line.Trim(), out var ip))
                        {
                            Logger.Info($"Loaded Banned IP: {line}");
                            ips.Add(ip);
                        }
                }
                else
                {
                    Logger.Info($"'{path}' was not found or you don't have permission to read the file");
                }

                _bannedIps.Replace(ips);
            }

            KickBannedClients();

            return _bannedIps.Snapshot().Count;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to read banned.txt");
            return -1;
        }
    }

    private void KickBannedClients()
    {
        var sync = _serverSync;
        if (sync == null) return;

        foreach (var client in _connectedClients.Values)
            try
            {
                if (sync.FindSession(client.ClientSession)?.Socket.RemoteEndPoint is IPEndPoint endPoint &&
                    _bannedIps.Contains(endPoint.Address))
                {
                    Logger.Warn($"Kicking client with banned IP after reloading banned.txt - {endPoint.Address}");
                    KickClient(client, NetworkMessage.DisconnectReasonCode.BANNED, ConnectionCloseReason.BannedIp);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error kicking banned client after reloading banned.txt");
            }
    }

    /// <summary>
    ///     Removes an IP from the banned IPs in memory (it takes effect for the next connection straight away)
    ///     and from banned.txt, leaving the rest of the file as it was.
    /// </summary>
    public UnbanResult UnbanIp(IPAddress ip)
    {
        lock (_banFileLock)
        {
            var wasBanned = _bannedIps.Remove(ip);
            var persisted = true;

            try
            {
                var path = GetBanFilePath();
                if (File.Exists(path))
                {
                    var lines = File.ReadAllLines(path);
                    var kept = lines.Where(line => !(IPAddress.TryParse(line.Trim(), out var parsed) && parsed.Equals(ip)))
                        .ToArray();

                    if (kept.Length != lines.Length)
                    {
                        wasBanned = true;

                        var temp = path + ".tmp";
                        File.WriteAllLines(temp, kept);
                        File.Move(temp, path, true);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error saving banned.txt after unbanning");
                persisted = false;
            }

            if (wasBanned) Logger.Info($"Unbanned IP: {ip}");

            return new UnbanResult(wasBanned, persisted);
        }
    }


    private static string NormalizePath(string path)
    {
        // Taken from https://stackoverflow.com/a/21058121 on 2018-06-22
        return Path.GetFullPath(new Uri(path).LocalPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }


    public void KickClient(SRClientBase client)
    {
        KickClient(client, NetworkMessage.DisconnectReasonCode.KICKED);
    }

    /// <summary>Closes the client's connection after telling it why (kicked or banned).</summary>
    public void KickClient(SRClientBase client, NetworkMessage.DisconnectReasonCode reason,
        ConnectionCloseReason? logReason = null)
    {
        if (client != null)
            try
            {
                (_serverSync.FindSession(client.ClientSession) as SRSClientSession)?.DisconnectWithNotice(reason, false,
                    logReason);
            }
            catch (Exception e)
            {
                Logger.Error(e, "Error kicking client");
            }
    }

    public void WriteBanIP(SRClientBase client)
    {
        try
        {
            var remoteIpEndPoint = _serverSync.FindSession(client.ClientSession)?.Socket.RemoteEndPoint as IPEndPoint;

            if (remoteIpEndPoint == null) return;

            lock (_banFileLock)
            {
                _bannedIps.Add(remoteIpEndPoint.Address);

                File.AppendAllText(GetCurrentDirectory() + Path.DirectorySeparatorChar + "banned.txt",
                    remoteIpEndPoint.Address + "\r\n");
            }
            
            KickClient(client, NetworkMessage.DisconnectReasonCode.BANNED);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error saving banned client");
        }
    }
}

/// <summary>Result of removing an IP from the ban list: it was banned, and banned.txt was updated.</summary>
public readonly record struct UnbanResult(bool WasBanned, bool Persisted);
