using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Application = System.Windows.Application;
using Screen = System.Windows.Forms.Screen;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

// SC-Radio: el servidor avisa de por que corta la conexion (expulsado, baneado, o IP baneada al conectar) y se le dice
// al jugador. Tras el aviso no hay reconexion automatica (MainWindowViewModel.ScRadioReconnect): queda desconectado y
// volver a conectar es cosa del jugador (un baneado que insiste solo recibe el aviso otra vez; no hay bucle).
public partial class MainWindowViewModel : IHandle<ServerDisconnectNoticeMessage>
{
    // Ultimo aviso del servidor de la conexion en curso (null: ninguno). Se borra al empezar cada conexion.
    private NetworkMessage.DisconnectReasonCode? _scRadioServerNotice;

    public Task HandleAsync(ServerDisconnectNoticeMessage message, CancellationToken cancellationToken)
    {
        _scRadioServerNotice = message.Reason;
        Logger.Warn($"SC-Radio: el servidor corta la conexion: {message.Reason}");

        // Con -ocultoHastaConectar el launcher es quien da la cara: un dialogo aqui dejaria el proceso abierto y el
        // launcher ya tiene la linea "SC-Radio EAM: ..." con el motivo. Una vez mostrada la radio, si hay dialogo.
        if (ScRadioStartupOptions.StillHidden)
            return Task.CompletedTask;

        // Sin esperar al dialogo: este metodo corre dentro del bucle de lectura de la conexion.
        _ = Application.Current.Dispatcher.BeginInvoke(new Action(() => _ = ScRadioShowServerNoticeAsync(message.Reason)));
        return Task.CompletedTask;
    }

    // Resultado de conexion que corresponde al aviso del servidor, o null si no hubo.
    // Escribe la linea "SC-Radio EAM: ..." (prefijo "no disponible": los launchers anteriores la tratan como un fallo).
    private ScRadioConnectResult? ScRadioNoticeResult()
    {
        switch (_scRadioServerNotice)
        {
            case NetworkMessage.DisconnectReasonCode.BANNED:
            case NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT:
                Logger.Warn("SC-Radio EAM: no disponible (baneado del servidor)");
                return ScRadioConnectResult.Banned;
            case NetworkMessage.DisconnectReasonCode.KICKED:
                Logger.Warn("SC-Radio EAM: no disponible (expulsado del servidor)");
                return ScRadioConnectResult.Kicked;
            default:
                return null;
        }
    }

    private async Task ScRadioShowServerNoticeAsync(NetworkMessage.DisconnectReasonCode reason)
    {
        try
        {
            var kicked = reason == NetworkMessage.DisconnectReasonCode.KICKED;
            var heading = reason switch
            {
                NetworkMessage.DisconnectReasonCode.KICKED => Properties.ScRadio.NoticeKickedHeading,
                NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT => Properties.ScRadio.NoticeBannedOnConnectHeading,
                _ => Properties.ScRadio.NoticeBannedHeading
            };

            var page = new TaskDialogPage
            {
                Caption = Properties.ScRadio.NoticeCaption,
                Heading = heading,
                Text = kicked ? null : Properties.ScRadio.NoticeBannedText, // expulsado: solo el titulo
                Icon = kicked ? TaskDialogIcon.Warning : TaskDialogIcon.Error,
                Buttons = [TaskDialogButton.OK],
                SizeToContent = true
            };

            // Centrado sobre la radio y por encima de todo (el jugador puede estar en el juego):
            // 1) la ventana principal, si se ve; 2) si no, el panel "SC-Radio / AWACS", si se ve; 3) si no se ve
            // ninguna (minimizadas u ocultas), en el centro de la pantalla donde esta la radio.
            Form anchor = null;
            var handle = IntPtr.Zero;
            var main = Application.Current.MainWindow;
            if (ScRadioNoticeUsable(main)) handle = new WindowInteropHelper(main).Handle;
            else if (ScRadioNoticeUsable(_awacsRadioOverlay)) handle = new WindowInteropHelper(_awacsRadioOverlay).Handle;

            if (handle == IntPtr.Zero)
            {
                anchor = ScRadioNoticeScreenAnchor(_awacsRadioOverlay ?? (Window)main);
                handle = anchor.Handle;
            }

            // Windows centra el aviso con su tamano inicial, antes de ajustarlo al texto: queda algo descentrado.
            // Al crearse se coloca por encima de todo y con su centro en el de la ventana dueno (o, con el ancla,
            // en el centro de su pantalla); se repite en cuanto la ventana ha tomado su tamano final.
            var ownerHandle = handle;
            page.Created += (_, _) =>
            {
                try
                {
                    var dialog = page.BoundDialog.Handle;
                    ScRadioCenterNotice(dialog, ownerHandle);
                    _ = Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                        new Action(() => ScRadioCenterNotice(dialog, ownerHandle)));
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "SC-Radio: no se pudo colocar el aviso");
                }
            };

            try
            {
                await TaskDialog.ShowDialogAsync(handle, page, TaskDialogStartupLocation.CenterOwner);
            }
            finally
            {
                anchor?.Dispose();
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "SC-Radio: no se pudo mostrar el aviso del servidor");
        }
    }

    // Centro del dialogo = centro del dueno (limitado a la zona de trabajo de su pantalla) y siempre por encima.
    private static void ScRadioCenterNotice(IntPtr dialog, IntPtr owner)
    {
        if (!GetWindowRect(dialog, out var d) || !GetWindowRect(owner, out var o))
        {
            SetWindowPos(dialog, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
            return;
        }

        var width = d.Right - d.Left;
        var height = d.Bottom - d.Top;
        var x = (o.Left + o.Right) / 2 - width / 2;
        var y = (o.Top + o.Bottom) / 2 - height / 2;

        var area = Screen.FromHandle(owner).WorkingArea;
        x = Math.Max(area.Left, Math.Min(x, area.Right - width));
        y = Math.Max(area.Top, Math.Min(y, area.Bottom - height));

        SetWindowPos(dialog, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE);
    }

    // Una ventana sirve de dueno si se ve de verdad: visible y no minimizada.
    private static bool ScRadioNoticeUsable(Window w)
    {
        return w != null && w.IsVisible && w.WindowState != WindowState.Minimized
               && new WindowInteropHelper(w).Handle != IntPtr.Zero;
    }

    // Ventana invisible y minima en el centro de la pantalla donde esta (o estaba) la radio: sirve de dueno para
    // que el aviso salga centrado alli. Se busca la pantalla con la posicion normal de la ventana (vale aunque este
    // minimizada u oculta); sin ventana, la pantalla principal.
    private static Form ScRadioNoticeScreenAnchor(Window radio)
    {
        var screen = Screen.PrimaryScreen;
        var hwnd = radio == null ? IntPtr.Zero : new WindowInteropHelper(radio).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(hwnd, ref placement))
            {
                var r = placement.rcNormalPosition;
                screen = Screen.FromRectangle(new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }
        }

        var area = screen.WorkingArea;
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Size = new System.Drawing.Size(1, 1),
            Opacity = 0
        };
        form.Show();
        // Windows no deja una ventana de 1x1: se coloca por su tamano real, con su centro en el de la pantalla.
        form.Location = new System.Drawing.Point(area.Left + area.Width / 2 - form.Width / 2,
            area.Top + area.Height / 2 - form.Height / 2);
        return form;
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NATIVE_RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [StructLayout(LayoutKind.Sequential)]
    private struct NATIVE_RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public System.Drawing.Point ptMinPosition;
        public System.Drawing.Point ptMaxPosition;
        public NATIVE_RECT rcNormalPosition;
    }
}
