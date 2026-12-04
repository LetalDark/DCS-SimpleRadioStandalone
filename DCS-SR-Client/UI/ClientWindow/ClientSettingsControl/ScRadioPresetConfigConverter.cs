using System;
using System.Globalization;
using System.Windows.Data;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Properties;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.ClientSettingsControl;

// SC-Radio: el desplegable "Origen de los canales guardados" lista los nombres del enum ServerPresetConfiguration
// (USE_SERVER_ONLY_IF_SET...), que es lo que se guarda en el perfil. Solo se cambia lo que se ve: el valor
// seleccionado sigue siendo el nombre del enum.
public class ScRadioPresetConfigConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string) switch
        {
            "USE_SERVER_ONLY_IF_SET" => ScRadio.SetPresetServerOnly,
            "USE_CLIENT_ONLY" => ScRadio.SetPresetClientOnly,
            "USE_CLIENT_AND_SERVER_IF_SET" => ScRadio.SetPresetBoth,
            _ => value
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
