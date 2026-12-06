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

    // SC-Radio: la pestana Controles va solo en castellano (decision del usuario: sin multilenguaje por ahora), sea cual
    // sea el idioma de Windows. Sus textos viven solo en ScRadio.es.resx (claves Ctl*, KeyboardDevice) o, si ya existian
    // en los dos idiomas, se leen siempre de ahi (GetEs). Si algun dia se traduce, volver a Get y anadir el ingles a ScRadio.resx.
    private static readonly CultureInfo Spanish = new("es");

    private static string GetEs(string name)
    {
        return ResourceManager.GetString(name, Spanish) ?? name;
    }

    public static string SettingsTooltip => Get(nameof(SettingsTooltip));
    public static string CompactTooltip => Get(nameof(CompactTooltip));
    public static string NormalViewTooltip => Get(nameof(NormalViewTooltip));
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
    public static string ClientListMoreBelow => Get(nameof(ClientListMoreBelow));
    public static string AudioTab => Get(nameof(AudioTab));
    public static string SettingsTab => Get(nameof(SettingsTab));
    public static string AboutTab => Get(nameof(AboutTab));
    public static string AboutBasedOn => Get(nameof(AboutBasedOn));
    public static string AboutOriginalProject => Get(nameof(AboutOriginalProject));
    public static string AboutLicence => Get(nameof(AboutLicence));
    public static string AlreadyRunningCaption => Get(nameof(AlreadyRunningCaption));
    public static string AlreadyRunningHeading => Get(nameof(AlreadyRunningHeading));
    public static string AlreadyRunningText => Get(nameof(AlreadyRunningText));
    public static string ElevateErrorCaption => Get(nameof(ElevateErrorCaption));
    public static string ElevateErrorHeading => Get(nameof(ElevateErrorHeading));
    public static string ElevateErrorText => Get(nameof(ElevateErrorText));
    public static string AudioOutputCaption => Get(nameof(AudioOutputCaption));
    public static string AudioOutputHeading => Get(nameof(AudioOutputHeading));
    public static string AudioOutputText => Get(nameof(AudioOutputText));
    public static string WindowResetCaption => Get(nameof(WindowResetCaption));
    public static string WindowResetText => Get(nameof(WindowResetText));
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
    public static string AwacsPanelToggle => GetEs(nameof(AwacsPanelToggle));
    public static string CompactToggle => GetEs(nameof(CompactToggle));
    public static string PinToggle => GetEs(nameof(PinToggle));
    public static string PowerToggle => GetEs(nameof(PowerToggle));
    // SC-Radio: boton "Simultanea" del panel AWACS (solo castellano; ver GetEs)
    public static string SimulOn => GetEs(nameof(SimulOn));
    public static string SimulOff => GetEs(nameof(SimulOff));
    public static string SimulTooltip => GetEs(nameof(SimulTooltip));
    // SC-Radio: altavoz de las barras de volumen del panel AWACS (solo castellano; ver GetEs)
    public static string VolumeMuteTooltip => GetEs(nameof(VolumeMuteTooltip));
    public static string VolumeUnmuteTooltip => GetEs(nameof(VolumeUnmuteTooltip));
    // SC-Radio: textos de la pestana Controles (solo castellano; ver GetEs)
    // SC-Radio: textos de la pestana Ajustes que no son de Resources.resx (solo castellano; ver GetEs)
    public static string SetToggleOn => GetEs(nameof(SetToggleOn));
    public static string SetToggleOff => GetEs(nameof(SetToggleOff));
    public static string SetChannelLeft => GetEs(nameof(SetChannelLeft));
    public static string SetChannelCenter => GetEs(nameof(SetChannelCenter));
    public static string SetChannelRight => GetEs(nameof(SetChannelRight));
    public static string SetProfileNamePrompt => GetEs(nameof(SetProfileNamePrompt));
    public static string SetProfileCreate => GetEs(nameof(SetProfileCreate));
    public static string SetProfileCancel => GetEs(nameof(SetProfileCancel));
    public static string SetProfileRename => GetEs(nameof(SetProfileRename));
    public static string SetPresetServerOnly => GetEs(nameof(SetPresetServerOnly));
    public static string SetPresetClientOnly => GetEs(nameof(SetPresetClientOnly));
    public static string SetPresetBoth => GetEs(nameof(SetPresetBoth));
    public static string SetRestartCaption => GetEs(nameof(SetRestartCaption));
    public static string SetRestartText => GetEs(nameof(SetRestartText));
    public static string SetRestartExpandText => GetEs(nameof(SetRestartExpandText));
    public static string SetAdminCaption => GetEs(nameof(SetAdminCaption));
    public static string SetAdminText => GetEs(nameof(SetAdminText));
    public static string SetErrorCaption => GetEs(nameof(SetErrorCaption));
    public static string SetErrorRenameDefault => GetEs(nameof(SetErrorRenameDefault));
    public static string SetErrorDeleteDefault => GetEs(nameof(SetErrorDeleteDefault));
    public static string SetConfirmCaption => GetEs(nameof(SetConfirmCaption));
    public static string SetConfirmDelete(string name) => string.Format(GetEs(nameof(SetConfirmDelete)), name);
    public static string CtlTab => GetEs(nameof(CtlTab));
    public static string CtlRescan => GetEs(nameof(CtlRescan));
    public static string CtlHeaderDevice => GetEs(nameof(CtlHeaderDevice));
    public static string CtlHeaderButton => GetEs(nameof(CtlHeaderButton));
    public static string CtlSet => GetEs(nameof(CtlSet));
    public static string CtlClear => GetEs(nameof(CtlClear));
    public static string CtlNone => GetEs(nameof(CtlNone));
    public static string CtlPress => GetEs(nameof(CtlPress));
    public static string KeyboardDevice => GetEs(nameof(KeyboardDevice));
    public static string XboxDevice => GetEs(nameof(XboxDevice));
    public static string KeyCtrl => GetEs(nameof(KeyCtrl));
    public static string KeyAlt => GetEs(nameof(KeyAlt));
    public static string KeyShift => GetEs(nameof(KeyShift));
    public static string KeyAltGr => GetEs(nameof(KeyAltGr));
    public static string KeyCtrlRight => GetEs(nameof(KeyCtrlRight));
    public static string KeyShiftRight => GetEs(nameof(KeyShiftRight));
    public static string CtlRescanTitle => GetEs(nameof(CtlRescanTitle));
    public static string CtlRescanText => GetEs(nameof(CtlRescanText));
    public static string CtlDeviceErrorTitle => GetEs(nameof(CtlDeviceErrorTitle));
    public static string CtlPtt => GetEs(nameof(CtlPtt));
    public static string CtlIntercom => GetEs(nameof(CtlIntercom));
    public static string CtlIntercomPtt => GetEs(nameof(CtlIntercomPtt));
    public static string CtlUp100 => GetEs(nameof(CtlUp100));
    public static string CtlUp10 => GetEs(nameof(CtlUp10));
    public static string CtlUp1 => GetEs(nameof(CtlUp1));
    public static string CtlUp01 => GetEs(nameof(CtlUp01));
    public static string CtlUp001 => GetEs(nameof(CtlUp001));
    public static string CtlUp0001 => GetEs(nameof(CtlUp0001));
    public static string CtlDown100 => GetEs(nameof(CtlDown100));
    public static string CtlDown10 => GetEs(nameof(CtlDown10));
    public static string CtlDown1 => GetEs(nameof(CtlDown1));
    public static string CtlDown01 => GetEs(nameof(CtlDown01));
    public static string CtlDown001 => GetEs(nameof(CtlDown001));
    public static string CtlDown0001 => GetEs(nameof(CtlDown0001));
    public static string CtlToggleGuard => GetEs(nameof(CtlToggleGuard));
    public static string CtlNextRadio => GetEs(nameof(CtlNextRadio));
    public static string CtlPreviousRadio => GetEs(nameof(CtlPreviousRadio));
    public static string CtlToggleEncryption => GetEs(nameof(CtlToggleEncryption));
    public static string CtlEncryptionUp => GetEs(nameof(CtlEncryptionUp));
    public static string CtlEncryptionDown => GetEs(nameof(CtlEncryptionDown));
    public static string CtlChannelUp => GetEs(nameof(CtlChannelUp));
    public static string CtlChannelDown => GetEs(nameof(CtlChannelDown));
    public static string CtlTransponderIdent => GetEs(nameof(CtlTransponderIdent));
    public static string CtlTransponderPower => GetEs(nameof(CtlTransponderPower));
    public static string CtlVolumeUp => GetEs(nameof(CtlVolumeUp));
    public static string CtlVolumeDown => GetEs(nameof(CtlVolumeDown));
    public static string CtlOverlay => GetEs(nameof(CtlOverlay));
    public static string CtlDeviceErrorText(string device) => string.Format(GetEs(nameof(CtlDeviceErrorText)), device);
    public static string MouseDevice => GetEs(nameof(MouseDevice));
    public static string MouseButton(int number) => string.Format(GetEs(nameof(MouseButton)), number);

    // Pestanas Cif. y Can. del panel (solo castellano, GetEs). El boton de cifrado muestra el ESTADO (Cifrado: SI / NO).
    public static string OvEncKeyLabel => GetEs(nameof(OvEncKeyLabel));
    public static string OvEncKeyText(int key) => string.Format(GetEs(nameof(OvEncKeyText)), key);
    public static string OvEncStateOn => GetEs(nameof(OvEncStateOn));
    public static string OvEncStateOff => GetEs(nameof(OvEncStateOff));
    public static string OvChanLabel => GetEs(nameof(OvChanLabel));
    public static string OvChanNone => GetEs(nameof(OvChanNone));
    public static string OvChanNoFile => GetEs(nameof(OvChanNoFile));
    public static string OvChanCreate => GetEs(nameof(OvChanCreate));
    public static string OvChanPick => GetEs(nameof(OvChanPick));
    public static string OvPresetCreatedText(string path) => string.Format(GetEs(nameof(OvPresetCreatedText)), path);
    public static string OvPresetCreatedCaption => GetEs(nameof(OvPresetCreatedCaption));

    // SC-Radio: textos de joystick, seta y mando Xbox en la pestana Controls (formato en Utils/ScRadioInputNames.cs)
    public static Utils.ScRadioInputLabels InputLabels => new()
    {
        Button = GetEs("InputButton"),
        Pov = GetEs("InputPov"),
        Dpad = GetEs("InputDpad"),
        Up = GetEs("InputDirUp"),
        Down = GetEs("InputDirDown"),
        Left = GetEs("InputDirLeft"),
        Right = GetEs("InputDirRight"),
        Centre = GetEs("InputDirCentre"),
        StickLeft = GetEs("InputStickLeft"),
        StickRight = GetEs("InputStickRight"),
        Back = GetEs("InputBack"),
        Start = GetEs("InputStart")
    };

    /// <summary>
    ///     Version que se ve en "Acerca de": "2.4.1.0-sc.2". Usa la version informativa del ensamblado (la release la
    ///     fija con el tag, ver sc-radio-release.yml) y si no existe, la numerica.
    /// </summary>
    public static string Version(string numericVersion)
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+'); // quita el hash de git si el SDK lo anade
            if (plus >= 0) info = info.Substring(0, plus);
        }

        return string.IsNullOrWhiteSpace(info) ? numericVersion : info;
    }

    /// <summary>Titulo de las ventanas: "SC-Radio" a secas (la version va en la pestana "Acerca de").</summary>
    public const string WindowTitle = "SC-Radio";

    /// <summary>"SC-Radio 2.4.1.0-sc.13": nombre y version del exe.</summary>
    public static string AboutVersion(string version)
    {
        return string.Format(CultureInfo.CurrentUICulture, Get(nameof(AboutVersion)), version);
    }

    /// <summary>"Jugadores conectados: {0}" con el numero ya puesto.</summary>
    public static string StatusPlayers(int count)
    {
        return string.Format(CultureInfo.CurrentUICulture, Get(nameof(StatusPlayers)), count);
    }
}
