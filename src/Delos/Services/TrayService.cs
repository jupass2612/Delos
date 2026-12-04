using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Delos.Services;

// icono en la bandeja; clic abre el mismo menu de la isla
public sealed class TrayService : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly ContextMenu _menu;

    public TrayService(ContextMenu menu)
    {
        _menu = menu;

        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Delos.ico"))!.Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Delos",
            Visible = true,
        };
        _icon.MouseUp += (_, _) => ShowMenu();
        _menu.Opened += OnMenuOpened;
    }

    void ShowMenu()
    {
        // sin target el menu sale donde esta el cursor
        _menu.PlacementTarget = null;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    // sin foco el menu no se cierra al dar clic afuera
    void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (PresentationSource.FromVisual(_menu) is HwndSource src)
            Interop.NativeMethods.SetForegroundWindow(src.Handle);
    }

    public void Dispose()
    {
        _menu.Opened -= OnMenuOpened;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
