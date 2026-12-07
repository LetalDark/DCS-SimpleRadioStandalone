using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: el panel de radios no se acopla (Snap) ni se maximiza: ni al arrastrarlo a un borde o esquina de cualquier
// monitor, ni con doble clic en la zona de arrastre, ni con Win+flechas. Se mueve y se redimensiona como siempre.
//
// Como: el Snap solo se ofrece a ventanas con WS_MAXIMIZEBOX. Se quita ese bit al crearse la ventana y un gancho de
// mensajes (a) lo vuelve a quitar si algo lo repone (WM_STYLECHANGING: WPF reescribe los estilos al cambiar ShowInTaskbar,
// ResizeMode, etc.), (b) descarta SC_MAXIMIZE y el doble clic en el titulo. WS_THICKFRAME no se toca (redimensionar con
// el agarre y los bordes) ni las posiciones: no hay nada en pixeles, asi que no depende del DPI de cada monitor.
public static class ScRadioNoSnap
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    /// <summary>Desactiva el Snap de la ventana, ya creada o por crear. Se llama una vez, desde el constructor.</summary>
    public static void Attach(Window window)
    {
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply(window);
        else window.SourceInitialized += (_, _) => Apply(window);
    }

    private static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        HwndSource.FromHwnd(handle)?.AddHook(WndProc);

        var style = (uint)GetWindowLongPtr(handle, ScRadioNoSnapRules.GWL_STYLE).ToInt64();
        var stripped = ScRadioNoSnapRules.StripMaximizeBox(style);
        if (stripped != style) SetWindowLongPtr(handle, ScRadioNoSnapRules.GWL_STYLE, (IntPtr)stripped);
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case ScRadioNoSnapRules.WM_STYLECHANGING when ScRadioNoSnapRules.IsStyleChange(wParam.ToInt64()):
                // lParam = STYLESTRUCT { styleOld, styleNew }: se corrige el estilo nuevo antes de que se aplique
                var styleNew = (uint)Marshal.ReadInt32(lParam, 4);
                var fixedStyle = ScRadioNoSnapRules.StripMaximizeBox(styleNew);
                if (fixedStyle != styleNew) Marshal.WriteInt32(lParam, 4, (int)fixedStyle);
                break;

            case ScRadioNoSnapRules.WM_SYSCOMMAND when ScRadioNoSnapRules.IsMaximizeCommand(wParam.ToInt64()):
            case ScRadioNoSnapRules.WM_NCLBUTTONDBLCLK when ScRadioNoSnapRules.IsCaptionDoubleClick(wParam.ToInt64()):
                handled = true;
                return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }
}
