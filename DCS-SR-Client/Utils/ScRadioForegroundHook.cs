using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;

// SC-Radio: engancha un panel a EVENT_SYSTEM_FOREGROUND (sin sondeo) y, en cada cambio de ventana en primer plano, le
// vuelve a poner HWND_TOPMOST sin moverlo, sin cambiarle el tamano y sin activarlo (nunca roba el foco). Ver
// ScRadioTopmostKeeper. Se crea y se libera (Dispose) en el hilo de la interfaz: el aviso llega por su bucle de mensajes.
public sealed class ScRadioForegroundHook : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private readonly Window _window;
    private readonly ScRadioTopmostKeeper _keeper;
    private readonly WinEventProc _callback; // referencia propia: si no, el GC la recoge y Windows llama a una direccion muerta
    private IntPtr _hook;

    public ScRadioForegroundHook(Window window)
    {
        _window = window;
        _keeper = new ScRadioTopmostKeeper(ShouldAssert, Assert, Schedule);
        _callback = OnForeground;
        // WINEVENT_SKIPOWNPROCESS: los cambios entre ventanas de SC-Radio (Ajustes, avisos) no hacen nada.
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public bool IsHooked => _hook != IntPtr.Zero;

    private void OnForeground(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread,
        uint time)
    {
        _keeper.OnForegroundChanged();
    }

    // Solo si el usuario lo tiene siempre encima (Topmost) y se ve: no se reafirma un panel oculto ni minimizado, que
    // SetWindowPos podria dejar a la vista.
    private bool ShouldAssert()
    {
        return _hook != IntPtr.Zero && _window.Topmost && _window.IsVisible && _window.WindowState != WindowState.Minimized;
    }

    private void Assert()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;
        SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void Schedule(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _window.Dispatcher) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    public void Dispose()
    {
        _keeper.Stop();
        var hook = _hook;
        _hook = IntPtr.Zero;
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
    }
}
