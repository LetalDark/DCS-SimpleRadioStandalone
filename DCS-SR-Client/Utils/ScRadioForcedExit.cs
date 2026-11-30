using System;
using System.Diagnostics;
using System.Threading;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: salida forzada. Casi todos los hilos de trabajo del cliente (red, audio, entrada) son de primer plano: si uno
// no termina al cerrar, el proceso sigue vivo sin ventanas ni icono de bandeja (el cierre ordenado ya quito todo), con el
// microfono y los puertos cogidos y el launcher creyendo que SC-Radio sigue abierta.
//
// Begin() se llama al empezar cualquier cierre: escribe "SC-Radio: cerrando (<motivo>)" y arma un temporizador. Si el
// proceso sigue vivo a los 5 s, escribe una linea y llama a Environment.Exit(0); si ni siquiera eso lo termina (un
// manejador de salida atascado), 3 s despues lo mata. El cierre ordenado ya ha guardado ajustes y perfil: los almacenes
// de ajustes escriben su archivo en cada cambio y la ventana principal guarda su posicion en OnClosing, que va primero.
//
// La clase es una instancia (con Instance para la aplicacion) para poder probarla sin matar el proceso de pruebas.
public sealed class ScRadioForcedExit
{
    public const int ForceAfterSeconds = 5;
    public const int KillAfterSeconds = 3;

    public static readonly ScRadioForcedExit Instance = new(
        TimeSpan.FromSeconds(ForceAfterSeconds),
        TimeSpan.FromSeconds(KillAfterSeconds),
        LogManager.GetLogger(typeof(ScRadioForcedExit).FullName),
        Environment.Exit,
        () => Process.GetCurrentProcess().Kill(),
        LogManager.Flush);

    private readonly TimeSpan _forceAfter;
    private readonly TimeSpan _killAfter;
    private readonly ILogger _logger;
    private readonly Action<int> _exit;
    private readonly Action _kill;
    private readonly Action _flushLog;
    private readonly object _lock = new();

    // Referencias para que el recolector no se lleve los temporizadores antes de que disparen.
    private Timer _forceTimer;
    private Timer _killTimer;
    private bool _begun;

    public ScRadioForcedExit(TimeSpan forceAfter, TimeSpan killAfter, ILogger logger, Action<int> exit, Action kill,
        Action flushLog)
    {
        _forceAfter = forceAfter;
        _killAfter = killAfter;
        _logger = logger;
        _exit = exit;
        _kill = kill;
        _flushLog = flushLog;
    }

    // true si esta llamada empezo el cierre; las siguientes (otra via de cierre, OnExit) no hacen nada.
    public bool Begin(string reason)
    {
        lock (_lock)
        {
            if (_begun) return false;
            _begun = true;

            _logger.Info($"SC-Radio: cerrando ({reason})");
            _forceTimer = new Timer(_ => Force(), null, _forceAfter, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    private void Force()
    {
        try
        {
            _logger.Warn(
                $"SC-Radio: el proceso seguia vivo {_forceAfter.TotalSeconds:0.#} s despues de empezar a cerrar: salida forzada");
            _flushLog();
        }
        catch (Exception)
        {
            // el log no puede impedir la salida
        }

        lock (_lock)
        {
            _killTimer = new Timer(_ => _kill(), null, _killAfter, Timeout.InfiniteTimeSpan);
        }

        _exit(0);
    }
}
