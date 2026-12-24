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
///     Si el servidor ha rechazado, un intento se adelanta a los 47-50 s del corte: quien vuelve desde otra IP entra
///     cuando su conexion vieja lleva 45 s callada.
///     Solo actua si hubo una sesion aceptada por el servidor (<see cref="SessionStarted" />) y nada la ha dado por
///     terminada (<see cref="Stop" />).
/// </summary>
public sealed class ScRadioReconnect
{
    public const int SteadyDelaySeconds = 30;
    public const double Jitter = 0.2;
    public const int RefusalsForNewGuid = 2;

    // El intento adelantado tras un rechazo: entre 47 y 50 s desde el corte.
    public const int TakeoverRetrySeconds = 47;
    public const int TakeoverRetrySpreadSeconds = 3;

    // Antes, un rechazo puede ser solo la conexion vieja sin caducar: con otro identificador se quedaria en el servidor
    // como un usuario fantasma.
    public static readonly TimeSpan MinOutageForNewGuid = TimeSpan.FromSeconds(60);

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
    private DateTime _lostAgainAt;
    private DateTime _sessionStart;
    private int _step;

    /// <param name="attempt">
    ///     Un intento. El bool pide usar un identificador de cliente nuevo: pasado un minuto del corte, el servidor sigue
    ///     rechazando varias veces seguidas el que habia (lo puede tener cogido otra conexion).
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
        DateTime lostAt;
        lock (_lock)
        {
            if (_cts != null)
            {
                _lostAgain = true;
                _lostAgainAt = _now();
                return false;
            }

            if (!_armed) return false;
            lostAt = _now();
            if (lostAt - _sessionStart >= StableSession) _step = 0;
            _cts = new CancellationTokenSource();
            token = _cts.Token;
        }

        _ = RunAsync(lostAt, token);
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

    private async Task RunAsync(DateTime lostAt, CancellationToken token)
    {
        var refusals = 0; // seguidos
        var refused = false; // alguna vez desde el corte
        var lastAttempt = TimeSpan.Zero; // cuando salio, desde el corte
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
            if (refused && lastAttempt < TimeSpan.FromSeconds(TakeoverRetrySeconds))
                wait = ForTakeover(wait, _now() - lostAt);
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

            lastAttempt = _now() - lostAt;
            if (!renewed && refusals >= RefusalsForNewGuid && lastAttempt >= MinOutageForNewGuid)
            {
                newGuid = true;
                renewed = true;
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
                if (result == ScRadioReconnectResult.Connected)
                {
                    if (!_lostAgain)
                    {
                        _cts = null;
                        _sessionStart = _now();
                        break;
                    }

                    // entro y se volvio a caer: es otro corte
                    lostAt = _lostAgainAt;
                    refused = false;
                }
            }

            // sin llegar al servidor el identificador nuevo no se ha usado todavia: se pide otra vez
            if (result != ScRadioReconnectResult.Unreachable) newGuid = false;

            if (result == ScRadioReconnectResult.Refused)
            {
                refusals++;
                refused = true;
            }
            else
            {
                refusals = 0;
            }
        }

        if (!token.IsCancellationRequested) _log?.Invoke("conectado otra vez");
    }

    // Acorta la espera que se pasaria de los 47-50 s desde el corte, sin bajar nunca de la primera (2 s). Nunca la alarga.
    private TimeSpan ForTakeover(TimeSpan wait, TimeSpan sinceLost)
    {
        var target = TimeSpan.FromSeconds(TakeoverRetrySeconds + TakeoverRetrySpreadSeconds * _random());
        if (sinceLost + wait <= target) return wait;

        var shortest = TimeSpan.FromSeconds(FirstDelaysSeconds[0]);
        return target - sinceLost > shortest ? target - sinceLost : shortest;
    }
}
