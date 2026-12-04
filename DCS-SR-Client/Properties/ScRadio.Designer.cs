using System.Globalization;
using System.Reflection;
using System.Resources;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Properties;

// SC-Radio: acceso tipado a ScRadio.resx / ScRadio.es.resx. A mano (no generado): al anadir una clave al .resx,
// anadir aqui su propiedad. El idioma sale de CultureInfo.CurrentUICulture (Windows o -lang:xx, ver App.xaml.cs).
public static class ScRadio
{
    private static ResourceManager _resourceManager;

    private static ResourceManager ResourceManager =>
        _resourceManager ??= new ResourceManager(
            "Ciribob.DCS.SimpleRadio.Standalone.Client.Properties.ScRadio", typeof(ScRadio).Assembly);

    private static string Get(string name)
    {
        return ResourceManager.GetString(name, CultureInfo.CurrentUICulture) ?? name;
    }

    public static string SettingsTooltip => Get(nameof(SettingsTooltip));
    public static string RadioNotConnected => Get(nameof(RadioNotConnected));
    public static string RadioNoRadio => Get(nameof(RadioNoRadio));
    public static string ConnectTooltip => Get(nameof(ConnectTooltip));
    public static string DisconnectTooltip => Get(nameof(DisconnectTooltip));
    public static string StatusDisconnected => Get(nameof(StatusDisconnected));
    public static string StatusConnecting => Get(nameof(StatusConnecting));
    public static string ErrorNoFavourite => Get(nameof(ErrorNoFavourite));
    public static string ErrorMissingPassword => Get(nameof(ErrorMissingPassword));
    public static string ErrorWrongPassword => Get(nameof(ErrorWrongPassword));
    public static string ErrorNoResponse => Get(nameof(ErrorNoResponse));
    public static string NickEditTooltip => Get(nameof(NickEditTooltip));
    public static string NickAcceptTooltip => Get(nameof(NickAcceptTooltip));
    public static string NickDisconnectToChange => Get(nameof(NickDisconnectToChange));
    public static string ClientListEmpty => Get(nameof(ClientListEmpty));
    public static string ClientListYou => Get(nameof(ClientListYou));
    public static string ClientListTooltip => Get(nameof(ClientListTooltip));
    public static string ClientListMute => Get(nameof(ClientListMute));
    public static string ClientListUnmute => Get(nameof(ClientListUnmute));
    public static string ClientListSpeaking => Get(nameof(ClientListSpeaking));
    public static string AudioTab => Get(nameof(AudioTab));
    public static string ServersTab => Get(nameof(ServersTab));
    public static string ServerPassword => Get(nameof(ServerPassword));
    public static string ServersAddTitle => Get(nameof(ServersAddTitle));
    public static string ServersAddButton => Get(nameof(ServersAddButton));
    public static string ServersColName => Get(nameof(ServersColName));
    public static string ServersColAddress => Get(nameof(ServersColAddress));
    public static string ServersColPassword => Get(nameof(ServersColPassword));
    public static string ServersColDefault => Get(nameof(ServersColDefault));
    public static string ServersRemoveButton => Get(nameof(ServersRemoveButton));
    public static string AudioHeader => Get(nameof(AudioHeader));
    public static string AudioMic => Get(nameof(AudioMic));
    public static string AudioLevel => Get(nameof(AudioLevel));
    public static string AudioSpeakers => Get(nameof(AudioSpeakers));
    public static string AudioMicOutput => Get(nameof(AudioMicOutput));
    public static string AudioSpeakerBoost => Get(nameof(AudioSpeakerBoost));
    public static string AudioSpeakerLevel => Get(nameof(AudioSpeakerLevel));
    public static string ServersDefaultTooltip => Get(nameof(ServersDefaultTooltip));
    public static string NoticeCaption => Get(nameof(NoticeCaption));
    public static string NoticeKickedHeading => Get(nameof(NoticeKickedHeading));
    public static string NoticeBannedHeading => Get(nameof(NoticeBannedHeading));
    public static string NoticeBannedText => Get(nameof(NoticeBannedText));
    public static string NoticeBannedOnConnectHeading => Get(nameof(NoticeBannedOnConnectHeading));
    public static string ErrorBanned => Get(nameof(ErrorBanned));
    public static string ErrorKicked => Get(nameof(ErrorKicked));
    public static string AudioDeviceFailed(string wanted, string kept) => string.Format(Get(nameof(AudioDeviceFailed)), wanted, kept);
    public static string AwacsPanelToggle => Get(nameof(AwacsPanelToggle));
    public static string CompactToggle => Get(nameof(CompactToggle));
    public static string PinToggle => Get(nameof(PinToggle));
    public static string TalkingOn => Get(nameof(TalkingOn));
    public static string MouseDevice => Get(nameof(MouseDevice));
    public static string MouseButton(int number) => string.Format(Get(nameof(MouseButton)), number);

    // SC-Radio: textos de joystick, seta y mando Xbox en la pestana Controls (formato en Utils/ScRadioInputNames.cs)
    public static Utils.ScRadioInputLabels InputLabels => new()
    {
        Button = Get("InputButton"),
        Pov = Get("InputPov"),
        Dpad = Get("InputDpad"),
        Up = Get("InputDirUp"),
        Down = Get("InputDirDown"),
        Left = Get("InputDirLeft"),
        Right = Get("InputDirRight"),
        Centre = Get("InputDirCentre"),
        StickLeft = Get("InputStickLeft"),
        StickRight = Get("InputStickRight")
    };

    /// <summary>
    ///     Titulo de la ventana principal: "SC-Radio - 2.4.1.0-sc.2". Usa la version informativa del ensamblado
    ///     (la release la fija con el tag, ver sc-radio-release.yml) y si no existe, la numerica.
    /// </summary>
    public static string WindowTitle(string numericVersion)
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+'); // quita el hash de git si el SDK lo anade
            if (plus >= 0) info = info.Substring(0, plus);
        }

        return "SC-Radio - " + (string.IsNullOrWhiteSpace(info) ? numericVersion : info);
    }

    /// <summary>"Jugadores conectados: {0}" con el numero ya puesto.</summary>
    public static string StatusPlayers(int count)
    {
        return string.Format(CultureInfo.CurrentUICulture, Get(nameof(StatusPlayers)), count);
    }
}
