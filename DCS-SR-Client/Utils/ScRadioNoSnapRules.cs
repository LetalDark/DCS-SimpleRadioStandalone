namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: reglas puras (sin WPF ni Win32) para que Windows no acople ni maximice el panel de radios. El Snap de Windows
// (vista previa de acople en bordes y esquinas, maximizar en el borde superior, doble clic en la zona de arrastre y
// Win+flechas) solo se ofrece a las ventanas con WS_MAXIMIZEBOX; quitar ese bit lo apaga sin tocar WS_THICKFRAME, que es
// lo que permite redimensionar. Ver ScRadioNoSnap.
public static class ScRadioNoSnapRules
{
    public const uint WS_MAXIMIZEBOX = 0x00010000;

    public const int WM_SYSCOMMAND = 0x0112;
    public const int WM_NCLBUTTONDBLCLK = 0x00A3;
    public const int WM_STYLECHANGING = 0x007C;

    public const int GWL_STYLE = -16;
    public const int HTCAPTION = 2;
    public const int SC_MAXIMIZE = 0xF030;

    /// <summary>El estilo de ventana sin el bit de maximizar.</summary>
    public static uint StripMaximizeBox(uint style) => style & ~WS_MAXIMIZEBOX;

    /// <summary>true si el comando de sistema es maximizar (los 4 bits bajos de wParam los usa el sistema).</summary>
    public static bool IsMaximizeCommand(long wParam) => (wParam & 0xFFF0) == SC_MAXIMIZE;

    /// <summary>true si WM_STYLECHANGING cambia el estilo normal (GWL_STYLE) y no el extendido.</summary>
    public static bool IsStyleChange(long wParam) => wParam == GWL_STYLE;

    /// <summary>true si es el doble clic en la barra de titulo (HTCAPTION), que maximiza; DragMove lo produce en la zona de arrastre.</summary>
    public static bool IsCaptionDoubleClick(long wParam) => wParam == HTCAPTION;
}
