using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Delos.Dialogs;
using Delos.Services;

namespace Delos;

public partial class SettingsWindow : Window
{
    static SettingsWindow? _instance;
    readonly UpdateService _updates;
    bool _loading;

    SettingsWindow(UpdateService updates)
    {
        _updates = updates;
        InitializeComponent();

        BuildThemeCards();
        LoadValues();

        DataDirText.Text = AppPaths.DataDir;
        AboutVersion.Text = $"{_updates.VersionText} · tema {ThemeService.Current.Name}";
        ApiStatusText.Text = $"Escuchando en localhost:{Settings.ApiPort}";
        CurlText.Text = CurlExample;

        _updates.StateChanged += OnUpdatesChanged;
        ThemeService.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            _updates.StateChanged -= OnUpdatesChanged;
            ThemeService.Changed -= OnThemeChanged;
            _instance = null;
        };

        OnUpdatesChanged();
        // abre en Apariencia como en la propuesta
        NavAppearance.IsChecked = true;
    }

    // una sola ventana de ajustes a la vez
    public static void Open(UpdateService updates)
    {
        _instance ??= new SettingsWindow(updates);
        _instance.Show();
        if (_instance.WindowState == WindowState.Minimized) _instance.WindowState = WindowState.Normal;
        _instance.Activate();
    }

    static string CurlExample =>
        $"curl -X POST http://localhost:{Settings.ApiPort}/activities -H \"Content-Type: application/json\" " +
        "-d \"{\\\"title\\\":\\\"Compilando\\\",\\\"progress\\\":0.4}\"";

    // ---------- carga de valores ----------

    void LoadValues()
    {
        _loading = true;
        var s = SettingsService.Current;
        StartupToggle.IsChecked = SettingsService.StartWithWindows;
        FullscreenToggle.IsChecked = s.HideOnFullscreen;
        SpeedFast.IsChecked = s.OpenSpeed == "rapido";
        SpeedNormal.IsChecked = s.OpenSpeed is not ("rapido" or "lento");
        SpeedSlow.IsChecked = s.OpenSpeed == "lento";
        DownloadsToggle.IsChecked = s.DownloadsConnector;
        BluetoothToggle.IsChecked = s.BluetoothConnector;
        PrivacyToggle.IsChecked = s.PrivacyConnector;
        MeetingsToggle.IsChecked = s.MeetingsConnector;
        foreach (RadioButton card in ThemeCards.Children)
            card.IsChecked = card.Tag == ThemeService.Current;
        _loading = false;
    }

    // tarjetas con la mini isla de cada tema
    void BuildThemeCards()
    {
        foreach (var t in ThemeService.All)
        {
            var pill = new Border
            {
                Width = 72, Height = 18, CornerRadius = new CornerRadius(9),
                Background = Hex(t.Bg), BorderBrush = Hex(t.Border), BorderThickness = new Thickness(1),
                Child = new Border
                {
                    Width = 5, Height = 5, CornerRadius = new CornerRadius(2.5),
                    Background = Hex(t.Accent),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 6, 0),
                },
            };

            var preview = new Border
            {
                Height = 56, CornerRadius = new CornerRadius(8), Background = Hex(t.Desk),
                Padding = new Thickness(0, 8, 0, 0),
                Child = new Grid { Children = { pill }, VerticalAlignment = VerticalAlignment.Top },
            };
            pill.HorizontalAlignment = HorizontalAlignment.Center;

            var name = new TextBlock { Text = t.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 2, 0) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            var card = new RadioButton
            {
                Style = (Style)FindResource("ThemeCard"),
                Tag = t,
                Margin = new Thickness(6, 0, 6, 0),
                Content = new StackPanel { Children = { preview, name } },
            };
            System.Windows.Automation.AutomationProperties.SetName(card, $"Tema {t.Name}");
            card.Checked += (_, _) => { if (!_loading) ThemeService.Apply(t); };
            ThemeCards.Children.Add(card);
        }
    }

    static SolidColorBrush Hex(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    void OnThemeChanged(IslandTheme t)
    {
        AboutVersion.Text = $"{_updates.VersionText} · tema {t.Name}";
        LoadValues();
    }

    void OnUpdatesChanged() => Dispatcher.BeginInvoke(() =>
    {
        VersionText.Text = _updates.VersionText;
        ApplyUpdateBtn.Visibility = _updates.HasPending ? Visibility.Visible : Visibility.Collapsed;
        ApplyUpdateBtn.Content = $"Actualizar a v{_updates.PendingVersion}";
    });

    // ---------- navegacion ----------

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        // el evento puede llegar antes de que exista el contenido
        if (PageGeneral is null) return;
        PageGeneral.Visibility = Show(NavGeneral);
        PageAppearance.Visibility = Show(NavAppearance);
        PageShortcuts.Visibility = Show(NavShortcuts);
        PageApi.Visibility = Show(NavApi);
        PageConnectors.Visibility = Show(NavConnectors);
        PageUpdates.Visibility = Show(NavUpdates);
        PageAbout.Visibility = Show(NavAbout);
    }

    static Visibility Show(RadioButton nav) => nav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    // ---------- apariencia ----------

    void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.StartWithWindows = StartupToggle.IsChecked == true;
        // si la politica lo bloquea, el switch regresa al valor real
        StartupToggle.IsChecked = SettingsService.StartWithWindows;
    }

    void FullscreenToggle_Click(object sender, RoutedEventArgs e) =>
        SettingsService.Update(s => s.HideOnFullscreen = FullscreenToggle.IsChecked == true);

    void Speed_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string speed }) return;
        SettingsService.Update(s => s.OpenSpeed = speed);
    }

    // ---------- conectores ----------

    void ConnectorToggle_Click(object sender, RoutedEventArgs e) => SettingsService.Update(s =>
    {
        s.DownloadsConnector = DownloadsToggle.IsChecked == true;
        s.BluetoothConnector = BluetoothToggle.IsChecked == true;
        s.PrivacyConnector = PrivacyToggle.IsChecked == true;
        s.MeetingsConnector = MeetingsToggle.IsChecked == true;
    });

    // ---------- general ----------

    void OpenData_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppPaths.DataDir);
        OpenShell(AppPaths.DataDir);
    }

    void Restart_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).Restart();

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.Reset();
        ThemeService.Apply(ThemeService.All[0]);
        LoadValues();
    }

    // ---------- api ----------

    async void TestActivity_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var http = new HttpClient();
            await http.PostAsJsonAsync($"http://localhost:{Settings.ApiPort}/activities",
                new
                {
                    id = "delos-test",
                    title = "Prueba de Delos",
                    subtitle = "Toca un botón para cerrarla",
                    progress = 0.6,
                    actions = new[] { new { id = "ok", label = "Listo" }, new { id = "later", label = "Después" } },
                    ttl = 30,
                });
        }
        catch
        {
            ApiStatusText.Text = "La API no está disponible (¿puerto ocupado?)";
        }
    }

    void CopyCurl_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(CurlExample); } catch { }
    }

    // ---------- actualizaciones ----------

    void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = _updates.CheckAsync(silent: false);

    void ApplyUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updates.PendingVersion is { } v && DelosDialog.ConfirmUpdate(v))
            _updates.ApplyNow();
    }

    // ---------- ventana ----------

    void Uri_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Hyperlink { NavigateUri: { } uri }) OpenShell(uri.ToString());
    }

    static void OpenShell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { }
    }

    void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
