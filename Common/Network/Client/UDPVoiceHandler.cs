using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Client;

public class UDPVoiceHandler
{
    private static readonly TimeSpan UDP_VOIP_TIMEOUT = TimeSpan.FromSeconds(42); // seconds for timeout before redoing VoIP
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly ConcurrentBag<byte[]> _outgoing = new ConcurrentBag<byte[]>();
    private readonly byte[] _guidAsciiBytes;
    // SC-Radio: se crea con el objeto, para que una parada pedida antes de que arranque el hilo no se pierda. Parado ya
    // no vuelve a arrancar.
    private readonly CancellationTokenSource _stopRequest = new();
    private readonly IPEndPoint _serverEndpoint;
    private bool _started;
    private SemaphoreSlim _outgoingSemaphore = new SemaphoreSlim(0);

    public UDPVoiceHandler(string guid, IPEndPoint endPoint)
    {
        _guidAsciiBytes = Encoding.ASCII.GetBytes(guid);

        _serverEndpoint = endPoint;
    }

    public BlockingCollection<byte[]> EncodedAudio { get; } = new();


    public bool Ready
    {
        get => field;
        private set
        {
            if (Interlocked.CompareExchange(ref field, value, !value) != value)
            {
                EventBus.Instance.PublishOnUIThreadAsync(new VOIPStatusMessage(field));
            }
        }
    }

    public void Connect()
    {
        if (!Interlocked.CompareExchange(ref _started, true, false))
        {
            new Thread(StartUDP).Start();
        }
    }

    private UdpClient SetupListener()
    {
        Ready = false;
        var listener = new UdpClient();
        listener.Connect(_serverEndpoint);

        if (OperatingSystem.IsWindows())
        {
            try
            {
                listener.AllowNatTraversal(true);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Unable to set NAT traversal for UDP voice socket");
            }
        }

        return listener;
    }

    private void CloseListener(UdpClient listener)
    {
        Ready = false;
        try
        {
            listener.Close();
        }
        catch (Exception e)
        {
            Logger.Warn(e, "Failed to close listener");
        }
    }

    // SC-Radio: es un async void en su propio hilo: una excepcion que saliera de aqui cerraria el programa
    private async void StartUDP()
    {
        try
        {
            await RunUDP();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "SC-Radio: el hilo de voz ha terminado por un error");
        }
    }

    private async Task RunUDP()
    {
        // SC-Radio: enlazado al de parada, que puede llegar ya cancelado
        using (var run = CancellationTokenSource.CreateLinkedTokenSource(_stopRequest.Token))
        {
            var token = run.Token;
            UdpClient listener = null; // SC-Radio: se abre dentro del try; sin red, Connect lanza

            // Send a first ping to check connectivity.
            Logger.Info($"Pinging Server - Starting");
            var pingInterval = TimeSpan.FromSeconds(15);
            // SC-Radio: the server answers a ping it receives before this client is in its list, but ignores it, and no
            // voice reaches the client until the next one. So the first ones go every second.
            var quickPings = 5;

            // Initial states to avoid null checks and also avoid throwing before we enter the loop.
            var receiveTask = Task.FromException<UdpReceiveResult>(new Exception());
            var pingTask = Task.CompletedTask;
            var timeoutTask = Task.Delay(UDP_VOIP_TIMEOUT, token);
            var outgoingAvailableTask = _outgoingSemaphore.WaitAsync(token);
            while (!token.IsCancellationRequested)
            {
                try
                {
                    listener ??= SetupListener(); // SC-Radio

                    if (pingTask.IsCompletedSuccessfully)
                    {
                        // Send ping every 15s (every second at first).
                        await listener.SendAsync(_guidAsciiBytes, token);
                        pingTask = Task.Delay(quickPings-- > 0 ? TimeSpan.FromSeconds(1) : pingInterval, token); // SC-Radio
                    }

                    if (receiveTask.IsCompleted)
                    {
                        if (receiveTask.IsCompletedSuccessfully)
                        {
                            var bytes = receiveTask.Result.Buffer;
                            if (bytes?.Length == 22)
                            {
                                if (!Ready)
                                {
                                    Logger.Info($"Received initial Ping Back from Server");
                                }
                                Ready = true;
                                
                            }
                            else if (Ready && bytes?.Length > 22)
                            {
                                EncodedAudio.Add(bytes);
                            }

                            // Consider this a valid heartbeat. Reset the clock!
                            timeoutTask = Task.Delay(UDP_VOIP_TIMEOUT, token);
                        }

                        receiveTask = listener.ReceiveAsync(token).AsTask();
                    }


                    // Process send queue if in ready state.
                    if (Ready && outgoingAvailableTask.IsCompletedSuccessfully)
                    {
                        // Drain the queue.
                        // SC-Radio: la siguiente espera se pide antes de enviar: si el envio falla no se pide dos veces
                        outgoingAvailableTask = _outgoingSemaphore.WaitAsync(token);
                        if (_outgoing.TryTake(out var outgoing))
                        {
                            await listener.SendAsync(outgoing, token);
                        }
                    }

                    // Reset the socket on a timeout.
                    if (timeoutTask.IsCompletedSuccessfully)
                    {
                        Logger.Error("VoIP Timeout - Recreating VoIP Connection");


                        CloseListener(listener);
                        listener = null; // SC-Radio: si no se puede abrir ahora, se abre en la siguiente vuelta
                        pingTask = Task.CompletedTask;
                        timeoutTask = Task.Delay(UDP_VOIP_TIMEOUT, token);
                        receiveTask = Task.FromException<UdpReceiveResult>(new Exception());
                        listener = SetupListener();
                        receiveTask = listener.ReceiveAsync(token).AsTask();
                    }

                    // SC-Radio: hasta que el servidor responde no se envia nada, y esperar tambien por un envio pendiente
                    // (ya completada) haria girar el bucle sin pausa
                    await (Ready
                        ? Task.WhenAny(timeoutTask, pingTask, receiveTask, outgoingAvailableTask)
                        : Task.WhenAny(timeoutTask, pingTask, receiveTask));
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "Voice handler exception");
                    // Reset everything but the timeout.
                    // SC-Radio: una recepcion en espera se conserva; abandonada, se quedaria con el siguiente paquete
                    if (receiveTask.IsCompleted) receiveTask = Task.FromException<UdpReceiveResult>(new Exception());
                    pingTask = Task.CompletedTask;
                    // SC-Radio: sin esta espera un envio que falla siempre gira sin pausa
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), token);
                    }
                    catch (OperationCanceledException)
                    {
                    }

                    // SC-Radio: la voz atrasada no sirve, tampoco la encolada durante la espera
                    _outgoing.Clear();
                }
            }

            receiveTask = null;
            outgoingAvailableTask = null;
            pingTask = null;
            timeoutTask = null;

            if (listener != null) CloseListener(listener);
            _outgoing.Clear();

            Interlocked.Exchange(ref _started, false);

            Logger.Info("UDP Voice Handler Thread Stop");
        }
    }

    public void RequestStop()
    {
        try
        {
            _stopRequest.Cancel();
        }
        catch (Exception)
        {
        }
    }

    public bool Send(UDPVoicePacket udpVoicePacket, bool gatewayClient = false)
    {
        if (udpVoicePacket != null)
            try
            {
                if (!gatewayClient)
                {
                    udpVoicePacket.GuidBytes ??= _guidAsciiBytes;
                    udpVoicePacket.OriginalClientGuidBytes ??= _guidAsciiBytes;
                }
                
                _outgoing.Add(udpVoicePacket.EncodePacket());
                _outgoingSemaphore.Release(1);

                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Exception Sending Audio Message");
            }


        return false;
    }
}