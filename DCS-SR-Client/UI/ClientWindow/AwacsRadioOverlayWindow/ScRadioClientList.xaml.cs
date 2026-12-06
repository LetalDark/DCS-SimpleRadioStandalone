using System;
using System.Collections.Generic;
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
// El contador de gente de cada radio abre la misma lista solo con los de su frecuencia: Update(guids).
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
        Apply(ConnectedClientsSingleton.Instance.Clients
            .Select(pair => new ScRadioClientEntry(pair.Key, pair.Value?.Name ?? "---", pair.Key == self)));
    }

    /// <summary>
    ///     Igual que <see cref="Update()" /> pero solo con los jugadores de <paramref name="guids" /> (la lista que abre el
    ///     contador de una radio: tu y los de su frecuencia). Una fila por identificador, aunque ya no este en el servidor
    ///     (nombre "---"), para que el numero de filas sea el del contador. El mute y el semaforo son los mismos de
    ///     siempre (Muted del cliente compartido).
    /// </summary>
    public void Update(IReadOnlyCollection<string> guids)
    {
        var self = ClientStateSingleton.Instance.ShortGUID;
        Apply(guids.Select(guid =>
        {
            var known = ConnectedClientsSingleton.Instance.TryGetValue(guid, out var client);
            var name = known ? client?.Name : null;
            if (string.IsNullOrEmpty(name) && guid == self) name = ClientStateSingleton.Instance.LastSeenName;
            return new ScRadioClientEntry(guid, string.IsNullOrEmpty(name) ? "---" : name, guid == self);
        }));
    }

    /// <summary>Filas que tiene ahora la lista.</summary>
    public int RowCount => _current?.Length ?? 0;

    private void Apply(IEnumerable<ScRadioClientEntry> source)
    {
        var entries = ScRadioClientListLayout.Order(source, entry => entry.Name, entry => entry.IsSelf, entry => entry.Guid)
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

    // Lista abierta junto a un contador: si no cabe entera dentro del monitor, el area con scroll se acorta (el resto de la lista
    // no cambia). 'available' es el alto que se puede usar, ya en las unidades de la propia lista (sin la escala del panel).
    private const double ChromeHeight = 30; // margenes de arriba y abajo (12) + pie "N mas abajo" (14 + 4)

    internal void LimitHeight(double available)
    {
        var max = Math.Max(2 * ScRadioClientListLayout.RowHeight,
            Math.Min(ScRadioClientListLayout.RowHeight * ScRadioClientListLayout.MaxVisibleRows, available - ChromeHeight));
        if (Math.Abs(ListScroll.MaxHeight - max) > 0.01) ListScroll.MaxHeight = max;
    }

    // Pie "N mas abajo": cuantas filas quedan por debajo del area visible. Se recalcula con cada cambio del scroll (rueda,
    // barra, filas nuevas). Sin scroll no hay pie (Collapsed); con scroll, al llegar al final se oculta pero conserva el
    // hueco, para que la lista no cambie de alto mientras se desplaza.
    private void ListScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateMoreBelow();
    }

    private void UpdateMoreBelow()
    {
        if (ListScroll.ScrollableHeight <= 0)
        {
            MoreBelowText.Text = "";
            MoreBelowText.Visibility = Visibility.Collapsed;
            return;
        }

        var hidden = ScRadioClientListLayout.HiddenBelow(ListScroll.ExtentHeight, ListScroll.ViewportHeight, ListScroll.VerticalOffset);
        MoreBelowText.Text = ScRadioClientListLayout.MoreBelowText(hidden, Properties.ScRadio.ClientListMoreBelow);
        MoreBelowText.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Hidden;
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
