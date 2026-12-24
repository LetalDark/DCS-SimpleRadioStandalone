using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: como acabo un intento de reconexion.
public enum ScRadioReconnectResult
{
    /// <summary>Conectado otra vez (y dentro de EAM si lo estaba).</summary>
    Connected,

    /// <summary>No se llego al servidor.</summary>
    Unreachable,

    /// <summary>Se llego al servidor y no la acepto: cerro o no contesto.</summary>
    Refused,

    /// <summary>El servidor la acepto pero no se pudo volver a EAM.</summary>
    NotReady,

    /// <summary>El servidor ha rechazado la contrasena EAM: no se insiste.</summary>
    PasswordRejected
}

// SC-Radio: por que se deja de reconectar (o no se llega a empezar).
public enum ScRadioReconnectStop
{
    UserAction,
    Closing,
    Kicked,
    Banned,
    VersionMismatch,
    IdleTimeout,
    PasswordRejected,
    AudioError
}

/// <summary>
///     SC-Radio: reconexion automatica tras un corte. Logica pura, sin red ni interfaz (el pegamento esta en
///     MainWindowViewModel.ScRadioReconnect). Reintentos a los 2, 5, 10 y 20 s y despues cada 30 s, con hasta un 20 % mas
///     al azar para que no entren todos a la vez. Un solo intento en curso; entre intentos solo hay un temporizador.
///     Solo actua si hubo una sesion aceptada por el servidor (<see cref="SessionStarted" />) y nada la ha dado por
///     terminada (<see cref="Stop" />).
/// </summary>
public sealed class ScRadioReconnect
{
    public const int SteadyDelaySeconds = 30;
    public const double Jitter = 0.2;
    public const int RefusalsForNewGuid = 2;

    // Una sesion que dura menos no devuelve la espera al principio: si el servidor echa nada mas entrar, no se insiste
    // cada 2 s.
    public static readonly TimeSpan StableSession = TimeSpan.FromSeconds(60);

    private static readonly int[] FirstDelaysSeconds = { 2, 5, 10, 20 };

    private readonly Func<bool, CancellationToken, Task<ScRadioReconnectResult>> _attempt;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _lock = new();
    private readonly Action<string> _log;
    private readonly Func<DateTime> _now;
    private readonly Func<double> _random;

    private bool _armed; // hay una sesion que recuperar si se corta
    private CancellationTokenSource _cts; // null: no se esta reconectando
    private bool _lostAgain; // se volvio a caer con un intento en curso
    private DateTime _sessionStart;
    private int _step;

    /// <param name="attempt">
    ///     Un intento. El bool pide usar un identificador de cliente nuevo: el servidor ha rechazado varias veces seguidas
    ///     el que habia (lo puede tener cogido la conexion vieja desde otra IP).
    /// </param>
    public ScRadioReconnect(Func<bool, CancellationToken, Task<ScRadioReconnectResult>> attempt,
        Action<string> log = null, Func<TimeSpan, CancellationToken, Task> delay = null, Func<double> random = null,
        Func<DateTime> now = null)
    {
        _attempt = attempt;
        _log = log;
        _delay = delay ?? Task.Delay;
        _random = random ?? Random.Shared.NextDouble;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _cts != null;
            }
        }
    }

    /// <summary>El servidor ha aceptado una conexion: desde ahora, si se corta, se reconecta.</summary>
    public void SessionStarted()
    {
        lock (_lock)
        {
            if (_cts != null) return; // la de un intento: la da por buena su resultado
            _armed = true;
            _sessionStart = _now();
        }
    }

    /// <summary>La conexion se ha caido sin que el usuario la cerrara. True si con esto empieza a reconectar.</summary>
    public bool Lost()
    {
        CancellationToken token;
        lock (_lock)
        {
            if (_cts != null)
            {
                _lostAgain = true;
                return false;
            }

            if (!_armed) return false;
            if (_now() - _sessionStart >= StableSession) _step = 0;
            _cts = new CancellationTokenSource();
            token = _cts.Token;
        }

        _ = RunAsync(token);
        return true;
    }

    /// <summary>Se acabo: no se reconecta (ni ahora ni si se cae la sesion actual). True si estaba reconectando.</summary>
    public bool Stop(ScRadioReconnectStop reason)
    {
        CancellationTokenSource cts;
        lock (_lock)
        {
            _armed = false;
            _step = 0;
            cts = _cts;
            _cts = null;
        }

        if (cts == null) return false;
        cts.Cancel();
        _log?.Invoke($"cancelada ({reason})");
        return true;
    }

    private async Task RunAsync(CancellationToken token)
    {
        var refusals = 0;
        var newGuid = false;
        var renewed = false;

        while (!token.IsCancellationRequested)
        {
            int step;
            lock (_lock)
            {
                step = _step;
                if (_step < FirstDelaysSeconds.Length) _step++;
            }

            var seconds = step < FirstDelaysSeconds.Length ? FirstDelaysSeconds[step] : SteadyDelaySeconds;
            var wait = TimeSpan.FromSeconds(seconds * (1 + Jitter * _random()));
            _log?.Invoke($"siguiente intento en {wait.TotalSeconds:0} s");

            try
            {
                await _delay(wait, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (token.IsCancellationRequested) return;
            lock (_lock)
            {
                _lostAgain = false;
            }

            ScRadioReconnectResult result;
            try
            {
                result = await _attempt(newGuid, token);
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested) return;
                _log?.Invoke($"fallo el intento: {e.Message}");
                result = ScRadioReconnectResult.Unreachable;
            }

            if (result == ScRadioReconnectResult.PasswordRejected)
            {
                if (!token.IsCancellationRequested) Stop(ScRadioReconnectStop.PasswordRejected);
                return;
            }

            lock (_lock)
            {
                if (token.IsCancellationRequested) return;
                if (result == ScRadioReconnectResult.Connected && !_lostAgain)
                {
                    _cts = null;
                    _sessionStart = _now();
                    break;
                }
            }

            // sin llegar al servidor el identificador nuevo no se ha usado todavia: se pide otra vez
            if (result != ScRadioReconnectResult.Unreachable) newGuid = false;

            if (result != ScRadioReconnectResult.Refused)
            {
                refusals = 0;
            }
            else if (++refusals >= RefusalsForNewGuid && !renewed)
            {
                newGuid = true;
                renewed = true;
            }
        }

        if (!token.IsCancellationRequested) _log?.Invoke("conectado otra vez");
    }
}
