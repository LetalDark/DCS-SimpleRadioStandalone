using System;
using System.Collections.Generic;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.RadioChannels;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: pegamento entre la memoria de radios (ScRadioRadioMemory, logica pura) y las radios reales del cliente en una
// conexion EAM. DCSRadioSyncHandler solo crea el ejecutor al empezar el bucle EAM, le avisa despues de cada vuelta y le
// pide Flush al acabar.
//
// Una vuelta del bucle EAM (200 ms) es: se procesa la lista de radios del archivo (que la primera vez, y cada vez que cambia
// el intercom, deja las radios como las define el archivo) y se avisa aqui. Si en esa vuelta cambio el unitId se restaura lo
// recordado sobre las radios recien reseteadas; despues se apunta el estado de las radios (y se escribe con retardo).
internal sealed class ScRadioRadioMemoryRadios
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly DCSRadio[] _source; // las radios tal como las define el archivo de radios (la definicion)
    private readonly ScRadioRadioMemorySession _session;
    private long _appliedUnitId = -1;
    private long _selectionUnitId = -1; // unitId para el que ya se restauro la radio seleccionada
    private bool _warnedFailure;

    private ScRadioRadioMemoryRadios(DCSRadio[] source, ScRadioRadioMemorySession session)
    {
        _source = source;
        _session = session;
    }

    /// <summary>
    ///     Crea el ejecutor de esta conexion. Con la lista de radios que impone el servidor no se recuerda ni se restaura nada
    ///     (sin sesion), pero el arranque por defecto (solo la radio 1 encendida) se aplica igual, una vez por conexion.
    /// </summary>
    public static ScRadioRadioMemoryRadios Start(DCSRadio[] source, bool serverPreset)
    {
        if (source == null) return null;
        if (serverPreset) return new ScRadioRadioMemoryRadios(source, null);

        var path = ScRadioRadioMemory.FilePath(GlobalSettingsStore.Path);
        ScRadioRadioMemoryRadios runner = null;
        var session = new ScRadioRadioMemorySession(path, ScRadioRadioMemorySession.DefaultDelay, failed =>
        {
            if (runner is { _warnedFailure: false })
            {
                runner._warnedFailure = true;
                Logger.Warn($"SC-Radio: no se pudo guardar {failed}");
            }
        });
        runner = new ScRadioRadioMemoryRadios(source, session);
        return runner;
    }

    /// <summary>Despues de cada vuelta del bucle EAM (ya procesada la lista de radios con ese <paramref name="unitId" />).</summary>
    public void AfterCycle(long unitId)
    {
        try
        {
            var info = ClientStateSingleton.Instance.DcsPlayerRadioInfo;
            if (info == null || !info.IsCurrent()) return;

            if (_session == null)
            {
                // sin memoria (lista del servidor): solo el arranque por defecto, en la primera vuelta de la conexion (el
                // cambio de intercom no lo repite: pisaria lo que el usuario haya encendido)
                if (_appliedUnitId == -1) RestoreOff(info);
                _appliedUnitId = unitId;
                return;
            }

            var unitChanged = _appliedUnitId != unitId;
            if (unitChanged)
            {
                _appliedUnitId = unitId;
                Restore(info);
            }

            var now = DateTime.UtcNow;

            // la seleccionada y la fijada solo mientras hay conexion (al desconectar el panel suelta la fijada)
            var connected = ClientStateSingleton.Instance.IsConnected;
            if (connected && _selectionUnitId != unitId)
            {
                _selectionUnitId = unitId;
                RestoreSelection(info);
            }

            // ON/OFF: despues de la radio seleccionada (si la fijada queda apagada se suelta) y antes de apuntar el estado
            if (unitChanged) RestoreOff(info);

            _session.Remember(LiveRadios(info), now);
            if (connected) RememberSelection(info, now);
            _session.Tick(now);
        }
        catch (Exception e)
        {
            // por ejemplo la lista de canales cambiando justo ahora: se vuelve a intentar en la vuelta siguiente
            Logger.Debug(e, "SC-Radio: memoria de radios");
        }
    }

    public void Flush()
    {
        try
        {
            _session?.Flush();
        }
        catch (Exception e)
        {
            Logger.Debug(e, "SC-Radio: memoria de radios (Flush)");
        }
    }

    private IEnumerable<ScRadioLiveRadio> LiveRadios(DCSPlayerRadioInfo info)
    {
        var count = Math.Min(info.radios.Length, _source.Length);
        for (var i = 1; i < count; i++)
        {
            var live = Live(info, i);
            if (live != null) yield return live;
        }
    }

    private ScRadioLiveRadio Live(DCSPlayerRadioInfo info, int i)
    {
        var fixedChannels = ClientStateSingleton.Instance.FixedChannels;
        if (i - 1 >= fixedChannels.Length) return null;

        var source = _source[i];
        var radio = info.radios[i];

        var channels = fixedChannels[i - 1].PresetChannels.ToArray()
            .Where(c => c.Value is double)
            .Select(c => new ScRadioChannel(c.Channel, (double)c.Value, c.Text ?? ""))
            .ToList();

        return new ScRadioLiveRadio(
            i,
            new ScRadioDefinition(source.name, (int)source.modulation, source.freqMin, source.freqMax,
                (int)source.freqMode, (int)source.encMode),
            radio.freq,
            radio.channel,
            radio.enc,
            radio.encKey,
            radio.volume,
            radio.scRadioMuted,
            (int)radio.encMode,
            (int)radio.volMode,
            channels,
            radio.scRadioOff);
    }

    private void RememberSelection(DCSPlayerRadioInfo info, DateTime now)
    {
        var selected = (int)info.selected;
        if (!ScRadioRadioMemory.CanRememberSelection(selected, info.radios.Length, i => (int)info.radios[i].modulation))
            return;

        var pin = ScRadioPinState.Instance;
        _session.RememberSelection(selected, pin.IsPinnedRadio(selected), now);
    }

    /// <summary>Pone la radio seleccionada y la fija si estaba fijada (Controls > Fijar radio), si sigue valiendo.</summary>
    private void RestoreSelection(DCSPlayerRadioInfo info)
    {
        var saved = _session.Snapshot();
        if (saved.Selected < 0 || saved.Selected >= info.radios.Length || saved.Selected >= _source.Length) return;

        var entry = saved.Radios.FirstOrDefault(e => e.Index == saved.Selected);
        var live = saved.Selected > 0 ? Live(info, saved.Selected) : null;
        var plan = ScRadioRadioMemory.PlanSelection(saved, entry, live, (int)info.radios[0].modulation,
            ScRadioPinState.Instance.IsPinned);
        if (!plan.Apply) return;

        info.selected = (short)plan.Selected;
        if (plan.Pin && !ScRadioPinState.Instance.IsPinned) ScRadioPinState.Instance.Toggle(plan.Selected);
        ReleasePinIfOff(info);
        ClientStateSingleton.Instance.LastSent = 0;
    }

    /// <summary>
    ///     Apaga las radios que toca: las que estaban apagadas y, sin nada recordado de ellas, todas menos la 1 (el cambio de
    ///     intercom no las resetea, pero una conexion nueva si).
    /// </summary>
    private void RestoreOff(DCSPlayerRadioInfo info)
    {
        var count = Math.Min(info.radios.Length, _source.Length);
        var changed = false;
        var pin = ScRadioPinState.Instance;

        for (var i = 1; i < count; i++)
        {
            var radio = info.radios[i];
            if (radio.scRadioOff) continue;

            var live = Live(info, i);
            if (!ScRadioRadioMemory.PlanOff(_session?.Get(i), live, info.selected, pin.PinnedId)) continue;

            radio.scRadioOff = true;
            changed = true;
        }

        // Una memoria con todas apagadas (archivo tocado a mano) deja la radio sin nada por donde hablar: la ultima encendida no
        // se apaga nunca, y con ninguna encendida se enciende la seleccionada si es una radio real, o la primera que exista.
        if (ScRadioPower.CountOn(info.radios) == 0)
        {
            var wake = -1;
            if (info.selected > 0 && info.selected < count && ScRadioPower.IsRealRadio(info.radios[info.selected].modulation))
                wake = info.selected;
            for (var i = 1; wake < 0 && i < count; i++)
                if (ScRadioPower.IsRealRadio(info.radios[i].modulation))
                    wake = i;

            if (wake > 0)
            {
                info.radios[wake].scRadioOff = false;
                changed = true;
            }
        }

        ReleasePinIfOff(info);

        if (changed) ClientStateSingleton.Instance.LastSent = 0;
    }

    /// <summary>
    ///     Una radio fijada y apagada no se queda asi al restaurar: queda seleccionada pero suelta. Se mira al fijar la recordada y
    ///     al apagar las recordadas, que pueden llegar en vueltas distintas (la seleccionada solo se restaura estando conectado).
    /// </summary>
    private static void ReleasePinIfOff(DCSPlayerRadioInfo info)
    {
        var pinned = ScRadioPinState.Instance.PinnedId;
        var off = pinned > 0 && pinned < info.radios.Length && info.radios[pinned].scRadioOff;
        ScRadioPinState.Instance.ReleaseIfOff(pinned, off);
    }

    private void Restore(DCSPlayerRadioInfo info)
    {
        var count = Math.Min(info.radios.Length, _source.Length);
        var changed = false;

        for (var i = 1; i < count; i++)
        {
            var saved = _session.Get(i);
            if (saved == null) continue;

            var live = Live(info, i);
            if (live == null) continue;

            var plan = ScRadioRadioMemory.Plan(saved, live);
            if (plan.IsEmpty) continue;

            var radio = info.radios[i];
            var model = ClientStateSingleton.Instance.FixedChannels[i - 1];

            if (plan.ApplyFrequency)
            {
                if (plan.Channel > 0)
                {
                    var preset = model.PresetChannels.ToArray().FirstOrDefault(c => c.Channel == plan.Channel);
                    if (preset != null)
                    {
                        RadioHelper.SelectRadioChannel(preset, i);
                        model.SelectedPresetChannel = preset;
                    }
                }
                else
                {
                    RadioHelper.UpdateRadioFrequency(plan.Freq, i, false, false);
                    model.SelectedPresetChannel = null;
                }
            }

            if (plan.ApplyEncryption)
            {
                radio.enc = plan.Enc;
                radio.encKey = (byte)plan.EncKey;
            }

            if (plan.ApplyVolume)
            {
                radio.volume = plan.Volume;
                radio.scRadioMuted = plan.Muted;
            }

            changed = true;
        }

        // que el servidor se entere de lo restaurado en la vuelta siguiente
        if (changed) ClientStateSingleton.Instance.LastSent = 0;
    }
}
