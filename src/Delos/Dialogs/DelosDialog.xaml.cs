using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Delos.Services;

namespace Delos.Dialogs;

// ventana unica para avisos de Delos (reemplaza MessageBox)
public partial class DelosDialog : Window
{
    // iconos de 24x24 estilo lucide
    const string UpdateIcon = "M21 12a9 9 0 1 1-3-6.7L21 8M21 3v5h-5";
    const string TimerIcon = "M10 2h4M12 14l3-3M12 22a8 8 0 1 0 0-16a8 8 0 1 0 0 16z";
    const string AlertIcon = "M12 9v4M12 17h.01M10.3 3.9L1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z";

    string? _linkUrl;
    Action? _secondaryAction;
    bool _secondaryCloses = true;
    bool _modal;

    DelosDialog()
    {
        InitializeComponent();
    }

    // confirmar actualizacion; true = actualizar ahora
    public static bool ConfirmUpdate(string version)
    {
        var d = new DelosDialog();
        d.SetIcon(UpdateIcon, danger: false);
        d.TitleText.Text = Loc.T($"Actualizar a v{version}");
        d.MessageText.Text = Loc.T("Delos se cierra unos segundos y vuelve a abrir con la versión nueva.");
        d.SetLink("Ver novedades", $"https://github.com/jupass2612/Delos/releases/tag/v{version}");
        d.SecondaryBtn.Content = Loc.T("Después");
        d.PrimaryBtn.Content = Loc.T("Actualizar ahora");
        return d.ShowModal();
    }

    // error no controlado; true = reiniciar Delos
    public static bool CrashError(Exception ex, string logPath)
    {
        var d = new DelosDialog();
        d.SetIcon(AlertIcon, danger: true);
        d.TitleText.Text = Loc.T("Delos tuvo un problema");
        d.MessageText.Text = Loc.T("La isla se cerró por un error inesperado. El detalle quedó guardado.");
        d.CodeBox.Visibility = Visibility.Visible;
        d.CodeText.Text = ex.GetType().Name;
        d.CodePath.Text = Loc.T(@"%APPDATA%\Delos\crash.log");
        d.SecondaryBtn.Content = Loc.T("Ver registro");
        d.PrimaryBtn.Content = Loc.T("Reiniciar Delos");

        // ver registro no cierra el aviso
        d._secondaryCloses = false;
        d._secondaryAction = () => OpenShell(logPath);

        // en errores el boton va a 16 del bloque de codigo
        ((FrameworkElement)d.PrimaryBtn.Parent).Margin = new Thickness(0, 16, 0, 0);
        return d.ShowModal();
    }

    // minutos para el temporizador; null = cancelado
    public static int? AskMinutes()
    {
        var d = new DelosDialog();
        d.SetIcon(TimerIcon, danger: false);
        d.TitleText.Text = Loc.T("Temporizador");
        d.MessageText.Text = Loc.T("¿Cuántos minutos? (de 1 a 600)");
        d.InputBox.Visibility = Visibility.Visible;
        d.InputBox.Text = Loc.T("30");
        d.SecondaryBtn.Content = Loc.T("Cancelar");
        d.PrimaryBtn.Content = Loc.T("Iniciar");
        d.Loaded += (_, _) =>
        {
            d.Activate();
            d.InputBox.Focus();
            d.InputBox.SelectAll();
        };
        if (!d.ShowModal()) return null;
        return int.TryParse(d.InputBox.Text.Trim(), out var m) && m is >= 1 and <= 600 ? m : null;
    }

    public static void About(string version)
    {
        var d = new DelosDialog();
        d.TitleBarText.Text = Loc.T("Acerca de");
        d.MessagePanel.Visibility = Visibility.Collapsed;
        d.AboutPanel.Visibility = Visibility.Visible;
        d.AboutVersion.Text = Loc.T($"{version} · tema {ThemeService.Current.Name}");
        d.Show();
        d.Activate();
    }

    bool ShowModal()
    {
        _modal = true;
        return ShowDialog() == true;
    }

    void SetIcon(string data, bool danger)
    {
        IconPath.Data = Geometry.Parse(data);
        IconChip.SetResourceReference(BackgroundProperty, danger ? "DangerChip" : "IslandChip");
        IconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, danger ? "Danger" : "Accent");
    }

    void SetLink(string text, string url)
    {
        LinkRun.Text = text;
        _linkUrl = url;
        LinkLine.Visibility = Visibility.Visible;
    }

    static void OpenShell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { /* sin navegador o sin archivo, no pasa nada */ }
    }

    void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void Primary_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    void Secondary_Click(object sender, RoutedEventArgs e)
    {
        _secondaryAction?.Invoke();
        if (_secondaryCloses) DialogResult = false;
    }

    void Close_Click(object sender, RoutedEventArgs e)
    {
        // en modal regresa false, en Acerca de solo cierra
        if (_modal) DialogResult = false;
        else Close();
    }

    void Link_Click(object sender, RoutedEventArgs e)
    {
        if (_linkUrl is not null) OpenShell(_linkUrl);
    }

    void Uri_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Hyperlink { NavigateUri: { } uri }) OpenShell(uri.ToString());
    }
}
