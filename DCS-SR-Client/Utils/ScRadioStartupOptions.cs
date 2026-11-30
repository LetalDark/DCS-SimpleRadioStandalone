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

    public const string EamNameArg = "-eamNombre=";

    private static readonly bool _requested;

    static ScRadioStartupOptions()
    {
        var args = Environment.GetCommandLineArgs();
        EamName = ParseEamName(args);
        var hidden = args.Any(a => a.Equals(HiddenUntilConnectedArg, StringComparison.OrdinalIgnoreCase));
        var eam = args.Any(a => a.Equals("-eam", StringComparison.OrdinalIgnoreCase));

        if (hidden && !eam)
            Logger.Warn($"SC-Radio: {HiddenUntilConnectedArg} necesita -eam; se ignora y SC-Radio arranca normal");

        _requested = hidden && eam;
    }

    /// <summary>
    ///     Nombre pedido con -eamNombre=&lt;nombre&gt; (sin distinguir mayusculas), o null si no viene o esta vacio.
    ///     MainWindow lo guarda como nombre EAM (LastSeenName) antes de conectar, igual que si se escribiera en Ajustes.
    ///     Los espacios se aceptan con comillas (-eamNombre="Mi Nombre", el sistema las quita) y tambien sin ellas: lo que
    ///     sigue a la opcion y no empieza por '-' se anade al nombre (-eamNombre=Mi Nombre -eam).
    /// </summary>
    public static string EamName { get; }

    internal static string ParseEamName(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith(EamNameArg, StringComparison.OrdinalIgnoreCase)) continue;

            var name = args[i].Substring(EamNameArg.Length);
            for (var j = i + 1; j < args.Length && !args[j].StartsWith("-"); j++)
                name += " " + args[j];

            name = name.Trim();
            // Comillas que hayan llegado literales (p. ej. un launcher que las escapo de mas).
            if (name.Length >= 2 && name[0] == '"' && name[^1] == '"') name = name.Substring(1, name.Length - 2).Trim();

            return name.Length == 0 ? null : name;
        }

        return null;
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
