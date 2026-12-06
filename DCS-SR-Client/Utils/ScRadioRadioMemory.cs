using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: memoria de las radios de una conexion EAM a otra (y entre sesiones): frecuencia o canal, clave de cifrado, cifrado
// activado, volumen y silencio de cada radio. Logica pura, sin WPF ni singletons (el pegamento con DCSRadio esta en
// ScRadioRadioMemoryRadios).
//
// Se guarda en un archivo propio (sc-radio-radios.json) junto a global.cfg, fuera de la lista de archivos del grupo: el
// launcher no lo pisa. Una entrada por radio (por su posicion en la lista de radios) con la definicion con la que se guardo:
// si la definicion de esa radio cambio (nombre, modulacion, limites, modo de frecuencia o de cifrado) no se restaura nada de
// ella. Un archivo ausente o estropeado es lo mismo que no tener nada guardado.

/// <summary>Como esta definida una radio en el archivo de radios (no su estado). Si cambia, lo recordado de esa radio no vale.</summary>
public sealed record ScRadioDefinition(string Name, int Modulation, double FreqMin, double FreqMax, int FreqMode, int EncMode);

/// <summary>Un canal de la lista de canales guardados de una radio (numero de canal, frecuencia en Hz y texto tal como sale).</summary>
public readonly record struct ScRadioChannel(int Channel, double Value, string Text);

/// <summary>Estado actual de una radio (definicion del archivo de radios + lo que lleva ahora el cliente).</summary>
public sealed record ScRadioLiveRadio(
    int Index,
    ScRadioDefinition Definition,
    double Freq,
    int Channel,
    bool Enc,
    int EncKey,
    float Volume,
    bool Muted,
    int LiveEncMode, // modo de cifrado que lleva ahora (0 si el servidor no permite cifrar)
    int LiveVolMode, // quien lleva el volumen ahora (1 = el panel)
    IReadOnlyList<ScRadioChannel> Channels,
    bool Off = false); // radio apagada con el boton ON/OFF

/// <summary>Lo recordado de una radio.</summary>
public sealed record ScRadioRadioEntry
{
    public int Index { get; init; }

    // definicion con la que se guardo
    public string Name { get; init; } = "";
    public int Modulation { get; init; }
    public double FreqMin { get; init; }
    public double FreqMax { get; init; }
    public int FreqMode { get; init; }
    public int EncMode { get; init; }

    // estado
    public double Freq { get; init; }
    public int Channel { get; init; } = -1;
    /// <summary>Texto del canal sin su numero ("Radio" de "1: Radio"); vacio si estaba en una frecuencia libre.</summary>
    public string ChannelText { get; init; }
    public bool Enc { get; init; }
    public int EncKey { get; init; }
    public float Volume { get; init; } = 1.0f;
    public bool Muted { get; init; }

    /// <summary>
    ///     Radio apagada con el boton ON/OFF. Un archivo de version 1 no lo trae: al leerlo se rellena con el arranque por
    ///     defecto (solo la radio 1 encendida, ver <see cref="ScRadioRadioMemory.Load" />).
    /// </summary>
    public bool Off { get; init; }
}

/// <summary>Contenido del archivo.</summary>
public sealed class ScRadioRadioFile
{
    // 2: lleva el estado ON/OFF de cada radio. La version 1 (sc.14 y sc.15, sin Off) se lee y se migra una vez; una build
    // anterior no lee la 2 (la ve como "otra version": arranca sin memoria y al escribir la deja en 1).
    public const int CurrentVersion = 2;
    public int Version { get; set; } = CurrentVersion;

    /// <summary>El archivo leido era de una version anterior y se migro: hay que escribirlo ya (si no, se migraria cada vez).</summary>
    [JsonIgnore]
    public bool Migrated { get; set; }
    public List<ScRadioRadioEntry> Radios { get; set; } = new();

    /// <summary>Radio seleccionada para transmitir (0 = intercom); -1 si no se guardo ninguna.</summary>
    public int Selected { get; set; } = -1;

    /// <summary>La radio seleccionada estaba fijada (Controls > Fijar radio).</summary>
    public bool Pinned { get; set; }
}

/// <summary>Que hay que poner al restaurar la radio seleccionada.</summary>
public sealed record ScRadioSelectionPlan(bool Apply, int Selected, bool Pin)
{
    public static readonly ScRadioSelectionPlan None = new(false, -1, false);
}

/// <summary>Que hay que poner en una radio al restaurarla (cada parte, solo si procede).</summary>
public sealed record ScRadioRestorePlan
{
    public bool ApplyFrequency { get; init; }
    /// <summary>Frecuencia en Hz (con <see cref="Channel" /> -1) o la del canal.</summary>
    public double Freq { get; init; }
    /// <summary>Numero de canal de la lista actual, o -1 para una frecuencia libre.</summary>
    public int Channel { get; init; } = -1;

    public bool ApplyEncryption { get; init; }
    public bool Enc { get; init; }
    public int EncKey { get; init; }

    public bool ApplyVolume { get; init; }
    public float Volume { get; init; }
    public bool Muted { get; init; }

    public bool IsEmpty => !ApplyFrequency && !ApplyEncryption && !ApplyVolume;
}

public static class ScRadioRadioMemory
{
    public const string FileName = "sc-radio-radios.json";

    // valores de DCSRadio.FreqMode / EncryptionMode / VolumeMode (la logica pura no conoce DCSRadio)
    public const int Overlay = 1;
    public const int EncryptionJustOverlay = 1;

    /// <summary>Unica radio que arranca encendida por defecto: la primera despues del intercom.</summary>
    public const int DefaultOnIndex = 1;

    /// <summary>Margen para dar por igual dos frecuencias de canal (Hz).</summary>
    private const double FreqTolerance = 1.0;

    public static string FilePath(string settingsFolder) => (settingsFolder ?? "") + FileName;

    // ------------------------------------------------------------------ guardar

    /// <summary>
    ///     La entrada que se guardaria para esta radio, o null si no hay que recordarla (indice 0 = intercom, desactivada,
    ///     intercom, MIDS o valores que no se pueden guardar). <paramref name="previous" /> es lo que habia: de ahi se
    ///     conserva lo que ahora no se puede leer bien (el cifrado cuando el servidor no deja cifrar, un canal cuyo texto no se
    ///     encuentra).
    /// </summary>
    public static ScRadioRadioEntry Capture(ScRadioLiveRadio live, ScRadioRadioEntry previous)
    {
        if (!Remembered(live)) return null;
        if (!double.IsFinite(live.Freq) || !double.IsFinite(live.Volume)) return null;

        var def = live.Definition;
        var same = previous != null && SameDefinition(previous, def);

        var freq = live.Freq;
        var channel = live.Channel > 0 ? live.Channel : -1;
        var text = "";
        if (channel > 0)
        {
            var found = live.Channels?.FirstOrDefault(c => c.Channel == channel);
            if (found is { } known && !string.IsNullOrEmpty(known.Text) && Close(known.Value, freq))
            {
                text = StripNumber(known.Text, channel);
            }
            else if (same && previous.Channel == channel && Close(previous.Freq, freq))
            {
                // la lista de canales no esta disponible ahora mismo: se conserva lo que habia
                text = previous.ChannelText ?? "";
            }
            else
            {
                channel = -1; // sin saber de que canal es, queda como frecuencia libre
            }
        }

        var encKnown = live.LiveEncMode == EncryptionJustOverlay;
        var enc = encKnown ? live.Enc : same && previous.Enc;
        var encKey = encKnown ? live.EncKey : same ? previous.EncKey : 0;

        var volume = Math.Clamp(live.Volume, 0f, 1f);
        var muted = live.LiveVolMode == Overlay && live.Muted && volume > 0f;

        return new ScRadioRadioEntry
        {
            Index = live.Index,
            Name = def.Name ?? "",
            Modulation = def.Modulation,
            FreqMin = def.FreqMin,
            FreqMax = def.FreqMax,
            FreqMode = def.FreqMode,
            EncMode = def.EncMode,
            Freq = freq,
            Channel = channel,
            ChannelText = text,
            Enc = enc,
            EncKey = Math.Clamp(encKey, 0, 255),
            Volume = volume,
            Muted = muted,
            Off = live.Off
        };
    }

    // ---------------------------------------------------------------- restaurar

    /// <summary>
    ///     Que restaurar en una radio recien conectada. Nada si no hay entrada o su definicion cambio. Frecuencia o canal:
    ///     solo si la frecuencia la lleva el panel; un canal solo si sigue en la lista con la misma frecuencia y texto (si no,
    ///     la radio se queda como esta); una frecuencia libre solo dentro de los limites. Cifrado: solo si la radio sigue
    ///     cifrando desde el panel (modo 1 y el servidor lo permite). Volumen y silencio juntos, solo si el volumen lo lleva el
    ///     panel.
    /// </summary>
    public static ScRadioRestorePlan Plan(ScRadioRadioEntry saved, ScRadioLiveRadio live)
    {
        var none = new ScRadioRestorePlan();
        if (saved == null || live == null || !Remembered(live) || saved.Index != live.Index) return none;
        if (!SameDefinition(saved, live.Definition)) return none;

        var plan = new ScRadioRestorePlan();

        if (live.Definition.FreqMode == Overlay && double.IsFinite(saved.Freq))
        {
            if (saved.Channel > 0)
            {
                var match = live.Channels?.Where(c => !string.IsNullOrEmpty(saved.ChannelText)
                                                      && Close(c.Value, saved.Freq)
                                                      && StripNumber(c.Text, c.Channel) == saved.ChannelText)
                    .Select(c => (ScRadioChannel?)c).FirstOrDefault();
                if (match is { } channel)
                    plan = plan with { ApplyFrequency = true, Freq = channel.Value, Channel = channel.Channel };
            }
            else if (saved.Freq >= live.Definition.FreqMin && saved.Freq <= live.Definition.FreqMax)
            {
                plan = plan with { ApplyFrequency = true, Freq = saved.Freq, Channel = -1 };
            }
        }

        if (live.LiveEncMode == EncryptionJustOverlay)
            plan = plan with { ApplyEncryption = true, Enc = saved.Enc, EncKey = Math.Clamp(saved.EncKey, 1, 252) };

        if (live.LiveVolMode == Overlay && double.IsFinite(saved.Volume))
        {
            var volume = Math.Clamp(saved.Volume, 0f, 1f);
            plan = plan with { ApplyVolume = true, Volume = volume, Muted = saved.Muted && volume > 0f };
        }

        return plan;
    }

    // ---------------------------------------------------------------- ON/OFF

    /// <summary>
    ///     La radio se apaga al restaurar. Con lo recordado de ella (misma radio, misma definicion): lo que se guardo. Sin
    ///     nada recordado (instalacion nueva, archivo ausente, radio sin entrada o con otra definicion) o sin memoria
    ///     (<paramref name="saved" /> null): el arranque por defecto, solo la radio <see cref="DefaultOnIndex" /> encendida,
    ///     y la seleccionada y la fijada se dejan encendidas (sin lo recordado no hay nada que respetar). Con algo recordado vale lo recordado, aunque
    ///     sea la seleccionada: una radio seleccionada puede estar apagada. Se aplica DESPUES de restaurar la seleccionada.
    /// </summary>
    public static bool PlanOff(ScRadioRadioEntry saved, ScRadioLiveRadio live, int selectedId, int pinnedId)
    {
        if (live == null || !Remembered(live)) return false;

        var remembered = saved != null && saved.Index == live.Index && SameDefinition(saved, live.Definition);
        if (remembered) return saved.Off;

        return live.Index != DefaultOnIndex && live.Index != selectedId && live.Index != pinnedId;
    }

    // -------------------------------------------------- radio seleccionada y fijada

    /// <summary>
    ///     La radio seleccionada se puede recordar: es el intercom (0) o una radio activa dentro de la lista. Una radio
    ///     desactivada o un indice fuera de la lista no se guarda (se queda lo que habia).
    /// </summary>
    public static bool CanRememberSelection(int selected, int radioCount, Func<int, int> modulationOf) =>
        selected >= 0 && selected < radioCount && modulationOf(selected) != (int)Modulation.DISABLED;

    /// <summary>
    ///     Que hacer con la radio seleccionada al restaurar. Nada si no hay nada guardado o ya hay una radio fijada (lo que
    ///     lleva el usuario manda). El intercom (0) vale si la radio 0 sigue siendo el intercom. Otra radio vale si hay lo
    ///     recordado de ella con la misma definicion y sigue siendo una radio normal; si no, la seleccionada se queda como
    ///     esta y tampoco se fija nada.
    /// </summary>
    public static ScRadioSelectionPlan PlanSelection(ScRadioRadioFile saved, ScRadioRadioEntry savedEntry,
        ScRadioLiveRadio live, int liveModulationOfIntercom, bool alreadyPinned)
    {
        if (saved == null || saved.Selected < 0 || alreadyPinned) return ScRadioSelectionPlan.None;

        if (saved.Selected == 0)
            return liveModulationOfIntercom == (int)Modulation.INTERCOM
                ? new ScRadioSelectionPlan(true, 0, saved.Pinned)
                : ScRadioSelectionPlan.None;

        if (live == null || live.Index != saved.Selected || !Remembered(live) || savedEntry == null
            || savedEntry.Index != saved.Selected || !SameDefinition(savedEntry, live.Definition))
            return ScRadioSelectionPlan.None;

        return new ScRadioSelectionPlan(true, saved.Selected, saved.Pinned);
    }

    // ------------------------------------------------------------------ ayudas

    /// <summary>Las radios que se recuerdan: las reales (no el intercom, ni desactivadas ni MIDS).</summary>
    public static bool Remembered(ScRadioLiveRadio live) =>
        live != null && live.Index > 0 && live.Definition != null
        && live.Definition.Modulation != (int)Modulation.DISABLED
        && live.Definition.Modulation != (int)Modulation.INTERCOM
        && live.Definition.Modulation != (int)Modulation.MIDS;

    public static bool SameDefinition(ScRadioRadioEntry entry, ScRadioDefinition def) =>
        entry != null && def != null
        && string.Equals(entry.Name ?? "", def.Name ?? "", StringComparison.Ordinal)
        && entry.Modulation == def.Modulation
        && Close(entry.FreqMin, def.FreqMin)
        && Close(entry.FreqMax, def.FreqMax)
        && entry.FreqMode == def.FreqMode
        && entry.EncMode == def.EncMode;

    /// <summary>"3: Radio" -> "Radio" (el texto del canal sin el numero que le pone la lista).</summary>
    public static string StripNumber(string text, int channel)
    {
        if (text == null) return "";
        var prefix = channel + ": ";
        return text.StartsWith(prefix, StringComparison.Ordinal) ? text.Substring(prefix.Length) : text;
    }

    private static bool Close(double a, double b) => Math.Abs(a - b) < FreqTolerance;

    // ----------------------------------------------------------- archivo en disco

    /// <summary>
    ///     Lee el archivo. Ausente, vacio, estropeado o de una version que no se conoce: sin nada guardado (nunca falla). Un
    ///     archivo de version 1 se migra (<see cref="ScRadioRadioFile.Migrated" />).
    /// </summary>
    public static ScRadioRadioFile Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new ScRadioRadioFile();

            var file = JsonSerializer.Deserialize<ScRadioRadioFile>(File.ReadAllText(path), ReadOptions);
            if (file == null || file.Radios == null
                                || (file.Version != ScRadioRadioFile.CurrentVersion && file.Version != 1))
                return new ScRadioRadioFile();

            // version 1: sin Off. Se migra una sola vez al arranque por defecto (solo la 1 encendida, y la seleccionada que
            // hubiera guardada tambien); se escribe ya como version actual y desde ahi se respeta lo guardado.
            var migrate = file.Version == 1;

            // solo entradas utilizables, una por radio (la ultima gana)
            var clean = new ScRadioRadioFile
            {
                Selected = file.Selected >= 0 && file.Selected < 100 ? file.Selected : -1,
                Pinned = file.Pinned && file.Selected >= 0 && file.Selected < 100,
                Migrated = migrate
            };
            foreach (var entry in file.Radios)
            {
                if (entry == null || entry.Index <= 0) continue;
                var kept = migrate ? entry with { Off = entry.Index != DefaultOnIndex && entry.Index != clean.Selected } : entry;
                clean.Radios.RemoveAll(e => e.Index == entry.Index);
                clean.Radios.Add(kept);
            }

            clean.Radios.Sort((a, b) => a.Index.CompareTo(b.Index));
            return clean;
        }
        catch (Exception)
        {
            return new ScRadioRadioFile();
        }
    }

    /// <summary>Escribe el archivo de golpe (se escribe aparte y se sustituye): nunca queda a medias. False si no se pudo.</summary>
    public static bool Save(string path, ScRadioRadioFile file)
    {
        var temp = path + ".tmp";
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            File.WriteAllText(temp, JsonSerializer.Serialize(file, WriteOptions));
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception)
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception)
            {
                // sin mas
            }

            return false;
        }
    }

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
}

/// <summary>
///     Lo recordado durante una conexion: se carga una vez, se actualiza con el estado de las radios y se escribe en disco con
///     retardo (hasta que pasan unos segundos sin cambios, para no escribir mientras se arrastra una barra) o al pedirlo
///     (<see cref="Flush" />, antes de que el cliente se cierre o se reseteen las radios). El reloj lo pone quien llama.
/// </summary>
public sealed class ScRadioRadioMemorySession
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(2);

    private readonly object _lock = new();
    private readonly string _path;
    private readonly TimeSpan _delay;
    private readonly Action<string> _onError;
    private readonly ScRadioRadioFile _file;
    private bool _dirty;
    private DateTime _lastChange;

    public ScRadioRadioMemorySession(string path, TimeSpan delay, Action<string> onError = null)
    {
        _path = path;
        _delay = delay;
        _onError = onError;
        _file = ScRadioRadioMemory.Load(path);
        _dirty = _file.Migrated; // lastChange = MinValue: se escribe en el primer Tick
    }

    /// <summary>Lo recordado de la radio <paramref name="index" />, o null.</summary>
    public ScRadioRadioEntry Get(int index)
    {
        lock (_lock)
        {
            return _file.Radios.FirstOrDefault(e => e.Index == index);
        }
    }

    public bool IsDirty
    {
        get
        {
            lock (_lock)
            {
                return _dirty;
            }
        }
    }

    /// <summary>Lo recordado de la radio seleccionada y fijada: (-1, false) si nada.</summary>
    public (int Selected, bool Pinned) GetSelection()
    {
        lock (_lock)
        {
            return (_file.Selected, _file.Pinned);
        }
    }

    /// <summary>El archivo tal como esta ahora (copia de lo recordado; solo para decidir cosas, no para escribirlo).</summary>
    public ScRadioRadioFile Snapshot()
    {
        lock (_lock)
        {
            return new ScRadioRadioFile
            {
                Version = _file.Version,
                Radios = new List<ScRadioRadioEntry>(_file.Radios),
                Selected = _file.Selected,
                Pinned = _file.Pinned
            };
        }
    }

    /// <summary>Apunta la radio seleccionada y si esta fijada. Un valor negativo se ignora.</summary>
    public void RememberSelection(int selected, bool pinned, DateTime now)
    {
        if (selected < 0) return;
        lock (_lock)
        {
            if (_file.Selected == selected && _file.Pinned == pinned) return;
            _file.Selected = selected;
            _file.Pinned = pinned;
            _dirty = true;
            _lastChange = now;
        }
    }

    /// <summary>Apunta el estado actual de las radios. Las que no se recuerdan (null) se dejan como estaban.</summary>
    public void Remember(IEnumerable<ScRadioLiveRadio> radios, DateTime now)
    {
        lock (_lock)
        {
            foreach (var live in radios)
            {
                if (live == null) continue;
                var previous = _file.Radios.FirstOrDefault(e => e.Index == live.Index);
                var captured = ScRadioRadioMemory.Capture(live, previous);
                if (captured == null || captured == previous) continue;

                _file.Radios.RemoveAll(e => e.Index == live.Index);
                _file.Radios.Add(captured);
                _file.Radios.Sort((a, b) => a.Index.CompareTo(b.Index));
                _dirty = true;
                _lastChange = now;
            }
        }
    }

    /// <summary>Escribe si hay cambios y han pasado el retardo sin mas cambios.</summary>
    public void Tick(DateTime now)
    {
        lock (_lock)
        {
            if (_dirty && now - _lastChange >= _delay) WriteLocked(now);
        }
    }

    /// <summary>Escribe ya si hay cambios pendientes.</summary>
    public void Flush()
    {
        lock (_lock)
        {
            if (_dirty) WriteLocked(DateTime.UtcNow);
        }
    }

    private void WriteLocked(DateTime now)
    {
        if (ScRadioRadioMemory.Save(_path, _file))
        {
            _dirty = false;
        }
        else
        {
            _lastChange = now; // se reintenta pasado el retardo, no en cada vuelta
            _onError?.Invoke(_path);
        }
    }
}
