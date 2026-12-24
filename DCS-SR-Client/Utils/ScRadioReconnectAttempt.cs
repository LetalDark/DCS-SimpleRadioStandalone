using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: lo que un intento de reconexion necesita del cliente.
public interface IScRadioReconnectLink
{
    /// <summary>False desde que la conexion en curso se cierra (o antes de empezarla).</summary>
    bool IsConnected { get; }

    /// <summary>Se ha llegado al servidor (conexion TCP abierta).</summary>
    bool TcpReached { get; }

    /// <summary>El servidor ha contestado y el audio y las radios del cliente estan en marcha.</summary>
    bool Ready { get; }

    bool EamAvailable { get; }

    bool InEam { get; }

    bool PasswordRejected { get; }

    /// <summary>Si la direccion se puede resolver ahora (sin bloquear ni avisar).</summary>
    Task<bool> CanResolveAsync(CancellationToken token);

    /// <summary>Empieza a conectar, sin avisos. No espera a que el servidor conteste.</summary>
    Task ConnectAsync(bool newGuid);

    /// <summary>Entra en EAM con la contrasena de la sesion anterior.</summary>
    Task SendPasswordAsync();

    void Disconnect();
}

// SC-Radio: un intento de reconexion de principio a fin (sin interfaz: se prueba con un enlace falso).
public static class ScRadioReconnectAttempt
{
    // lo mismo que espera TCPClientHandler al abrir la conexion, con margen
    public const int ConnectSeconds = 12;
    public const int ReplySeconds = 10;
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    public static async Task<ScRadioReconnectResult> RunAsync(IScRadioReconnectLink link, bool newGuid, bool eam,
        CancellationToken token, Func<TimeSpan, CancellationToken, Task> delay = null)
    {
        delay ??= Task.Delay;

        if (!await link.CanResolveAsync(token) || token.IsCancellationRequested)
            return ScRadioReconnectResult.Unreachable;

        await link.ConnectAsync(newGuid);
        await WaitAsync(() => !link.IsConnected || link.TcpReached, ConnectSeconds, delay, token);
        await WaitAsync(() => !link.IsConnected || link.Ready, ReplySeconds, delay, token);

        // cancelado: quien cancela se ocupa de la conexion
        if (token.IsCancellationRequested) return ScRadioReconnectResult.Unreachable;

        if (!link.IsConnected || !link.Ready)
        {
            var reached = link.TcpReached;
            if (link.IsConnected) link.Disconnect();
            return reached ? ScRadioReconnectResult.Refused : ScRadioReconnectResult.Unreachable;
        }

        if (!eam) return ScRadioReconnectResult.Connected;

        if (link.EamAvailable)
        {
            await link.SendPasswordAsync();
            await WaitAsync(() => !link.IsConnected || link.InEam || link.PasswordRejected, ReplySeconds, delay, token);
            if (token.IsCancellationRequested) return ScRadioReconnectResult.Unreachable;
            if (link.IsConnected && link.InEam) return ScRadioReconnectResult.Connected;
        }

        // Sin EAM no hay radio: no se deja conectado a medias.
        var rejected = link.PasswordRejected;
        if (link.IsConnected) link.Disconnect();
        return rejected ? ScRadioReconnectResult.PasswordRejected : ScRadioReconnectResult.NotReady;
    }

    // Espera a que se cumpla algo, mirando cada 200 ms (solo mientras dura un intento).
    private static async Task WaitAsync(Func<bool> done, int seconds, Func<TimeSpan, CancellationToken, Task> delay,
        CancellationToken token)
    {
        var polls = (int)(TimeSpan.FromSeconds(seconds) / Poll);
        try
        {
            for (var i = 0; i < polls && !done() && !token.IsCancellationRequested; i++)
                await delay(Poll, token);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
