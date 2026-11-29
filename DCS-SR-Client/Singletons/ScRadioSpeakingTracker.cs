using System;
using System.Collections.Concurrent;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;

// SC-Radio: quien esta hablando ahora mismo, por jugador, para el semaforo de la lista de jugadores del overlay AWACS.
// UDPClientAudioProcessor.UdpAudioDecode llama a Mark(guid) por cada paquete de voz que llega a una de MIS radios y
// que se reproduce (un jugador silenciado no marca: su audio se descarta antes). La lista lo lee con IsSpeaking.
// Mismo umbral que RadioReceivingState.IsReceiving de upstream (350 ms sin paquetes = ha dejado de hablar).
public static class ScRadioSpeakingTracker
{
    private const long SpeakingWindowMs = 350;

    private static readonly ConcurrentDictionary<string, long> LastAudioAt = new();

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
}
