using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;

// SC-Radio: lista de nicks conectados que sale bajo el estado del overlay AWACS (Popup de AwacsOverlay.xaml).
// El overlay llama a Update() con su temporizador mientras el Popup esta abierto.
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
            .Select(pair => new ScRadioClientEntry(pair.Value?.Name ?? "---", pair.Key == self))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.IsSelf)
            .ToArray();

        if (_current != null && entries.SequenceEqual(_current)) return;

        _current = entries;
        ClientItems.ItemsSource = entries;
        EmptyText.Visibility = entries.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // El Popup es hijo logico de containerPanel, que hace DragMove con el boton izquierdo: sin esto, hacer clic en
    // la lista arrastraria el overlay.
    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}

public sealed record ScRadioClientEntry(string Name, bool IsSelf);
