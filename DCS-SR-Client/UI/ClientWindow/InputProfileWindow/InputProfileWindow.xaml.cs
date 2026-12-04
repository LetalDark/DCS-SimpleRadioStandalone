using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using MahApps.Metro.Controls;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.InputProfileWindow;

/// <summary>
///     Interaction logic for InputProfileWindow.xaml
/// </summary>
public partial class InputProfileWindow : MetroWindow
{
    public delegate void CreateProfileCallback(string profileName);

    private readonly CreateProfileCallback _callback;


    public InputProfileWindow(CreateProfileCallback callback, bool rename = false, string initialText = "")
    {
        InitializeComponent();
        // SC-Radio: tema claro/oscuro solo de esta ventana (ver ThemeHelper).
        Utils.ThemeHelper.ApplyToWindow(this);
        _callback = callback;
        if (rename)
        {
            ProfileName.Text = initialText;
            CreateRename.Content = Properties.ScRadio.SetProfileRename; // SC-Radio: castellano
        }
    }

    private static string CleanString(string str)
    {
        var regexSearch = new string(Path.GetInvalidFileNameChars()) + new string(Path.GetInvalidPathChars());
        var r = new Regex(string.Format("[{0}]", Regex.Escape(regexSearch)));
        str = r.Replace(str, "").Replace(".cfg", "");

        if (str.Equals("default")) return str + " 1";

        return str.Trim();
    }

    private void CreateOrRename_Click(object sender, RoutedEventArgs e)
    {
        _callback(CleanString(ProfileName.Text));
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}