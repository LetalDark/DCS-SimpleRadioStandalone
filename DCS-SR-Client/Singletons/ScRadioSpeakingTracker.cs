using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;

// SC-Radio: quien esta hablando ahora mismo, por jugador, para el semaforo de la lista de jugadores del overlay AWACS.
// UDPClientAudioProcessor.UdpAudioDecode llama a Mark(guid) por cada paquete de voz que llega a una de MIS radios y
// que se reproduce (un jugador silenciado no marca: su audio se descarta antes). La lista lo lee con IsSpeaking.
// Mismo umbral que RadioReceivingState.IsReceiving de upstream (350 ms sin paquetes = ha dejado de hablar).
// Ademas, por radio: MarkRadio anota que ese jugador suena por ESA radio (y su nick) y el display de la tarjeta lee
// Speaking(radio) para enseñar a todos los que hablan a la vez (ver ScRadioSpeakerQueue).
public static class ScRadioSpeakingTracker
{
    private const long SpeakingWindowMs = 350;
    private const long ForgetAfterMs = 10000;

    private static readonly ConcurrentDictionary<string, long> LastAudioAt = new();

    private sealed record RadioMark(long At, long StartedAt, string Name, bool Secondary);

    private static readonly ConcurrentDictionary<(int Radio, string Guid), RadioMark> RadioMarks = new();

    /// <summary>Anota que acaba de llegar (y se va a oir) audio de ese jugador. Se llama desde el hilo de audio.</summary>
    public static void Mark(string clientGuid)
    {
        if (clientGuid == null) return;
        LastAudioAt[clientGuid] = Environment.TickCount64;
    }

    public static bool IsSpeaking(string clientGuid)
    {
        return clientGuid != null
               && LastAudioAt.TryGetValue(clientGuid, out var at)
               && Environment.TickCount64 - at < SpeakingWindowMs;
    }

    /// <summary>Anota que ese jugador suena ahora por esa radio (id de la radio que lo recibe). Se llama desde el hilo de audio.</summary>
    public static void MarkRadio(int radioId, string clientGuid, string name, bool secondary)
    {
        if (clientGuid == null || string.IsNullOrEmpty(name)) return;
        var now = Environment.TickCount64;
        // el comienzo de la transmision: el del primer paquete tras un silencio (mas de 350 ms sin paquetes)
        var startedAt = RadioMarks.TryGetValue((radioId, clientGuid), out var previous) && now - previous.At < SpeakingWindowMs
            ? previous.StartedAt
            : now;
        RadioMarks[(radioId, clientGuid)] = new RadioMark(now, startedAt, name, secondary);
    }

    /// <summary>
    ///     Quien suena ahora por esa radio (con audio en los ultimos 350 ms), por orden de comienzo de la transmision (los
    ///     empates, por guid, para que no dependa del orden interno del diccionario).
    /// </summary>
    public static List<ScRadioSpeaker> Speaking(int radioId)
    {
        var now = Environment.TickCount64;
        var found = new List<(long StartedAt, ScRadioSpeaker Speaker)>();
        foreach (var pair in RadioMarks)
        {
            var age = now - pair.Value.At;
            if (age >= ForgetAfterMs)
            {
                RadioMarks.TryRemove(pair.Key, out _);
                continue;
            }

            if (pair.Key.Radio == radioId && age < SpeakingWindowMs)
                found.Add((pair.Value.StartedAt, new ScRadioSpeaker(pair.Key.Guid, pair.Value.Name, pair.Value.Secondary)));
        }

        found.Sort((a, b) => a.StartedAt != b.StartedAt
            ? a.StartedAt.CompareTo(b.StartedAt)
            : string.CompareOrdinal(a.Speaker.Key, b.Speaker.Key));
        return found.ConvertAll(f => f.Speaker);
    }
}
