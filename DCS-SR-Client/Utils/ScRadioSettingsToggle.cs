namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: que hace el engranaje del panel con la ventana de Ajustes. Cerrada u oculta (o minimizada): se abre. Abierta
// pero sin estar delante (el programa no estaba activo, p. ej. se vino del juego): se trae al frente. Solo si ya esta
// delante (la ultima del programa en activarse es Ajustes): se oculta.
public enum ScRadioSettingsAction
{
    Show,
    Hide
}

public static class ScRadioSettingsToggle
{
    public static ScRadioSettingsAction Decide(bool visible, bool minimized, bool inFront)
    {
        return visible && !minimized && inFront ? ScRadioSettingsAction.Hide : ScRadioSettingsAction.Show;
    }
}
