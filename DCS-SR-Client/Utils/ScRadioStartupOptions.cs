using System;
using System.Linq;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: opciones de linea de comandos propias.
//
// -ocultoHastaConectar (solo con -eam): SC-Radio arranca sin ninguna ventana, ni icono de bandeja, ni boton en la barra
// de tareas. Se muestra normal si se conecta al servidor y entra en EAM; si no, escribe su linea "SC-Radio EAM: ..." en
// clientlog.txt y se cierra sin haberse visto. Lo usa un launcher para decidir que hacer con el resultado antes de que
// el usuario vea la radio. Sin -eam no hay resultado que esperar y la opcion se ignora (con un aviso en el log).
public static class ScRadioStartupOptions
{
    public const string HiddenUntilConnectedArg = "-ocultoHastaConectar";

    // Segundos maximos que SC-Radio se queda oculto sin tener un resultado (el launcher espera 60 s; los plazos internos
    // de conexion suman como mucho ~45 s). Pasado este tiempo escribe una linea y se cierra.
    public const int HiddenTimeoutSeconds = 55;

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private static readonly bool _requested;

    static ScRadioStartupOptions()
    {
        var args = Environment.GetCommandLineArgs();
        var hidden = args.Any(a => a.Equals(HiddenUntilConnectedArg, StringComparison.OrdinalIgnoreCase));
        var eam = args.Any(a => a.Equals("-eam", StringComparison.OrdinalIgnoreCase));

        if (hidden && !eam)
            Logger.Warn($"SC-Radio: {HiddenUntilConnectedArg} necesita -eam; se ignora y SC-Radio arranca normal");

        _requested = hidden && eam;
    }

    /// <summary>La opcion esta activa (se pidio junto con -eam).</summary>
    public static bool HiddenUntilConnected => _requested;

    /// <summary>
    ///     Aun no se ha mostrado SC-Radio con la opcion activa: no deben salir dialogos ni ventanas. Pasa a false al
    ///     mostrarla (conectado) o no vuelve a ser relevante (se cierra).
    /// </summary>
    public static bool StillHidden => _requested && !Revealed;

    public static bool Revealed { get; set; }
}
