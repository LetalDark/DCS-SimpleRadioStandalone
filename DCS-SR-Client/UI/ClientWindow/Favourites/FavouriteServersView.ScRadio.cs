using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.Favourites;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.Favourites;

// SC-Radio: la contrasena del servidor nunca se muestra en claro (ni en la caja de alta ni en la tabla).
// PasswordBox no admite enlace de datos: estos manejadores pasan el valor al ViewModel / a la fila.
public partial class FavouriteServersView
{
    private void NewPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is FavouriteServersViewModel viewModel)
            viewModel.NewEAMCoalitionPassword = ((PasswordBox)sender).Password;
    }

    // Al empezar a editar una celda de la tabla: carga la contrasena actual y da el foco.
    private void RowPasswordBox_Loaded(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        if (box.DataContext is ServerAddress address && !string.IsNullOrEmpty(address.EAMCoalitionPassword))
            box.Password = address.EAMCoalitionPassword;
        box.Focus();
        box.SelectAll();
    }

    private void RowPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        if (box.DataContext is not ServerAddress address) return;

        // Igual que al dar de alta: en blanco = sin contrasena (null). Si no cambia, no se guarda de nuevo.
        var value = string.IsNullOrWhiteSpace(box.Password) ? null : box.Password;
        if (value != address.EAMCoalitionPassword) address.EAMCoalitionPassword = value;
    }
}

/// <summary>Convierte la contrasena en puntos fijos (no revela ni el largo); vacia si no hay.</summary>
public class ScRadioPasswordMaskConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return string.IsNullOrEmpty(value as string) ? string.Empty : "••••••";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
