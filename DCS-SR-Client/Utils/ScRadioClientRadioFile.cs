using System;
using System.Collections.Generic;
using System.IO;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: que tarjetas tendra el panel AWACS al conectar, segun el archivo de radios del cliente. Es lo que carga
// DCSRadioSyncHandler al entrar en EAM (awacs-radios-custom.json y, si falta o no se lee, awacs-radios.json, en
// LastPresetsFolder o, vacio, en la carpeta de trabajo): se usa el mismo cargador. Si el servidor impone su propia lista
// (preset del servidor), eso solo se sabe al conectar y el panel se ajusta entonces.
//
// Se vuelve a leer cuando cambia alguno de los dos archivos (fecha o tamano), mirandolo como mucho una vez por segundo: el
// panel pregunta cada 80 ms.
internal static class ScRadioClientRadioFile
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(1);

    private static string _stamp;
    private static bool[] _visible;
    private static long _checkedAt = long.MinValue;

    /// <summary>Tarjetas 1..10 que habra al conectar, o <c>null</c> si no hay archivo valido (o sin tarjetas).</summary>
    public static bool[] PredictVisible()
    {
        var now = Environment.TickCount64;
        if (_checkedAt != long.MinValue && now - _checkedAt < CheckEvery.TotalMilliseconds) return Clone(_visible);
        _checkedAt = now;

        string folder;
        try
        {
            folder = GlobalSettingsStore.Instance.GetClientSetting(GlobalSettingsKeys.LastPresetsFolder).RawValue ??
                     string.Empty;
        }
        catch (Exception)
        {
            return Clone(_visible);
        }

        var stamp = Stamp(folder, DCSRadioSyncHandler.AWACS_RADIOS_CUSTOM_FILE) + "|" +
                    Stamp(folder, DCSRadioSyncHandler.AWACS_RADIOS_FILE);
        if (stamp == _stamp) return Clone(_visible);

        _stamp = stamp;
        _visible = Read(folder);
        return Clone(_visible);
    }

    private static bool[] Read(string folder)
    {
        var radios = DCSRadioSyncHandler.LoadClientCustomEAMRadio(folder, DCSRadioSyncHandler.AWACS_RADIOS_CUSTOM_FILE) ??
                     DCSRadioSyncHandler.LoadClientCustomEAMRadio(folder, DCSRadioSyncHandler.AWACS_RADIOS_FILE);
        if (radios == null) return null;

        var modulations = new List<Modulation?>(radios.Length);
        foreach (var radio in radios) modulations.Add(radio?.modulation);
        return ScRadioEamRadios.Visible(modulations);
    }

    private static string Stamp(string folder, string file)
    {
        try
        {
            var info = new FileInfo(Path.Combine(folder, file));
            return info.Exists ? $"{info.FullName}:{info.LastWriteTimeUtc.Ticks}:{info.Length}" : $"{info.FullName}:-";
        }
        catch (Exception)
        {
            return file + ":?";
        }
    }

    private static bool[] Clone(bool[] visible) => (bool[])visible?.Clone();
}
