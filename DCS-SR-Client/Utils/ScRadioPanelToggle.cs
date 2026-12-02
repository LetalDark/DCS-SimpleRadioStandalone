namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: que hace el atajo "Mostrar/ocultar panel" (y el boton equivalente de Ajustes) segun el estado del panel AWACS.
// El panel no se cierra nunca al ocultarlo (cerrarlo es cerrar SC-Radio): esconderlo es minimizarlo, o ocultarlo si no
// tiene boton en la barra de tareas, y mostrarlo es traerlo de vuelta. Sin panel (arranque) se crea.
public enum ScRadioPanelAction
{
    Create,
    Hide,
    Show
}

public static class ScRadioPanelToggle
{
    public static ScRadioPanelAction Decide(bool exists, bool visible, bool minimized)
    {
        if (!exists) return ScRadioPanelAction.Create;
        return visible && !minimized ? ScRadioPanelAction.Hide : ScRadioPanelAction.Show;
    }
}
