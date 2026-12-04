using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Forms = System.Windows.Forms;

namespace Delos.Services;

// icono en la bandeja; clic abre el mismo menu de la isla
public sealed class TrayService : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly ContextMenu _menu;
    readonly Func<IntPtr> _ownerHandle;

    // ownerHandle: ventana que toma el foco antes de abrir el menu desde la bandeja
    public TrayService(ContextMenu menu, Func<IntPtr> ownerHandle)
    {
        _menu = menu;
        _ownerHandle = ownerHandle;

        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Delos.ico"))!.Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Delos",
            Visible = true,
        };
        _icon.MouseUp += (_, _) => ShowMenu();
    }

    void ShowMenu()
    {
        // desde la bandeja hace falta foco para que se cierre al dar clic afuera
        // ojo: solo aqui; si el menu mismo toma foco, desde la isla se cierra solo
        Interop.NativeMethods.SetForegroundWindow(_ownerHandle());

        // sin target el menu sale donde esta el cursor
        _menu.PlacementTarget = null;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
