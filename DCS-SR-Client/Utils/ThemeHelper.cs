using System;
using System.Collections.Generic;
using System.Windows;
using ControlzEx.Theming;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

public static class ThemeHelper
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    // SC-Radio: el tema claro/oscuro ya NO es de la aplicacion entera. App.xaml deja Light.Blue para todo (panel
    // AWACS, compacta, tooltips, barras y popup de jugadores: igual que la release sc.12) y el tema elegido se pone solo
    // en las ventanas de Ajustes y las que se abren desde ella, en su propio Resources. Cada una se apunta aqui para que
    // el interruptor de Ajustes la cambie en caliente.
    private static readonly List<WeakReference<Window>> ThemedWindows = new();

    /// <summary>Nombre del tema de MahApps para el modo elegido.</summary>
    public static string ThemeName(bool darkMode) => darkMode ? "Dark.Blue" : "Light.Blue";

    /// <summary>
    ///     Aplica el tema elegido en Ajustes a esta ventana (llamar justo despues de InitializeComponent) y la apunta
    ///     para los cambios en caliente.
    /// </summary>
    public static void ApplyToWindow(Window window)
    {
        lock (ThemedWindows)
        {
            ThemedWindows.Add(new WeakReference<Window>(window));
        }

        window.Closed += (_, _) => Forget(window);
        ApplyTo(window, GlobalSettingsStore.Instance.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
    }

    /// <summary>Cambia en caliente el tema de las ventanas de Ajustes abiertas (no toca la aplicacion ni el panel).</summary>
    public static void ApplyTheme(bool darkMode)
    {
        List<Window> windows = new();
        lock (ThemedWindows)
        {
            foreach (var weak in ThemedWindows)
                if (weak.TryGetTarget(out var window))
                    windows.Add(window);
        }

        foreach (var window in windows) ApplyTo(window, darkMode);
    }

    private static void Forget(Window window)
    {
        lock (ThemedWindows)
        {
            ThemedWindows.RemoveAll(weak => !weak.TryGetTarget(out var w) || ReferenceEquals(w, window));
        }
    }

    private static void ApplyTo(Window window, bool darkMode)
    {
        var theme = ThemeName(darkMode);
        try
        {
            ThemeManager.Current.ChangeTheme(window, theme);
            Logger.Info($"Applied theme {theme} to {window.GetType().Name}");
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, $"Failed to apply theme {theme} to {window.GetType().Name}");
        }
    }
}
