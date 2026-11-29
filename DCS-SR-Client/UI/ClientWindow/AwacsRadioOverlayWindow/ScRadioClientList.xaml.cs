using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: lista de nicks conectados que sale bajo el estado del overlay AWACS (Popup de AwacsOverlay.xaml).
// El overlay llama a Update() con su temporizador (80 ms) mientras el Popup esta abierto: Update repinta la lista solo
// si cambia (jugadores, nombres u orden) y, si no, refresca en sitio el mute y el semaforo de "esta hablando".
public partial class ScRadioClientList : UserControl
{
    private ScRadioClientEntry[] _current;

    public ScRadioClientList()
    {
        InitializeComponent();
    }

    /// <summary>Relee ConnectedClientsSingleton y solo repinta si la lista (orden incluido) ha cambiado.</summary>
    public void Update()
    {
        var self = ClientStateSingleton.Instance.ShortGUID;
        var entries = ConnectedClientsSingleton.Instance.Clients
            .Select(pair => new ScRadioClientEntry(pair.Key, pair.Value?.Name ?? "---", pair.Key == self))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.IsSelf)
            .ThenBy(entry => entry.Guid, StringComparer.Ordinal)
            .ToArray();

        if (_current != null && entries.Select(e => e.Key).SequenceEqual(_current.Select(e => e.Key)))
        {
            // Misma lista: no se recrea nada (el clic en curso sobre un boton no se pierde); solo el estado vivo.
            foreach (var entry in _current) entry.Refresh();
            return;
        }

        foreach (var entry in entries) entry.Refresh();
        _current = entries;
        ClientItems.ItemsSource = entries;
        EmptyText.Visibility = entries.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // El Popup es hijo logico de containerPanel, que hace DragMove con el boton izquierdo: sin esto, hacer clic en
    // la lista arrastraria el overlay. (El boton de mute ya marca el evento como tratado por si mismo.)
    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}

/// <summary>Una fila de la lista: nick, mute (igual que "Toggle Mute" de la ClientListWindow de upstream) y semaforo.</summary>
public sealed class ScRadioClientEntry : INotifyPropertyChanged
{
    private bool _isMuted;
    private bool _isSpeaking;

    public ScRadioClientEntry(string guid, string name, bool isSelf)
    {
        Guid = guid;
        Name = name;
        IsSelf = isSelf;
        ToggleMute = new DelegateCommand(ToggleClientMute);
    }

    public string Guid { get; }
    public string Name { get; }
    public bool IsSelf { get; }
    public ICommand ToggleMute { get; }

    /// <summary>Identidad de la fila: si cambia, hay que repintar la lista.</summary>
    public (string, string, bool) Key => (Guid, Name, IsSelf);

    /// <summary>Estado del campo Muted del cliente en ConnectedClientsSingleton (el mismo que lee el audio de upstream).</summary>
    public bool IsMuted
    {
        get => _isMuted;
        private set => Set(ref _isMuted, value);
    }

    /// <summary>Esta llegando (y oyendose) audio suyo ahora mismo: ver ScRadioSpeakingTracker.</summary>
    public bool IsSpeaking
    {
        get => _isSpeaking;
        private set => Set(ref _isSpeaking, value);
    }

    public string MuteTooltip => IsMuted ? Properties.ScRadio.ClientListUnmute : Properties.ScRadio.ClientListMute;

    public event PropertyChangedEventHandler PropertyChanged;

    public void Refresh()
    {
        IsSpeaking = !IsSelf && ScRadioSpeakingTracker.IsSpeaking(Guid);
        IsMuted = !IsSelf && ConnectedClientsSingleton.Instance.TryGetValue(Guid, out var client) && client.Muted;
    }

    // Igual que SRClientListClient.ToggleClientMute de upstream: Muted del cliente compartido; tu propia fila no tiene mute.
    private void ToggleClientMute()
    {
        if (IsSelf || Guid == ClientStateSingleton.Instance.ShortGUID) return;
        if (!ConnectedClientsSingleton.Instance.TryGetValue(Guid, out var client)) return;

        client.Muted = !client.Muted;
        Refresh();
    }

    private void Set(ref bool field, bool value, [CallerMemberName] string property = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        if (property == nameof(IsMuted))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MuteTooltip)));
    }
}
