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
        BuildScreenOptions();
        BuildHotkeys();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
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
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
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
        OsdToggle.IsChecked = s.OsdConnector;
        BatteryToggle.IsChecked = s.BatteryConnector;
        NetworkToggle.IsChecked = s.NetworkConnector;
        ScreenshotToggle.IsChecked = s.ScreenshotConnector;
        ClipboardToggle.IsChecked = s.ClipboardConnector;
        CapsToggle.IsChecked = s.CapsLockConnector;
        PerformanceToggle.IsChecked = s.PerformanceConnector;
        WeatherToggle.IsChecked = s.WeatherConnector;
        VisualizerToggle.IsChecked = s.Visualizer;
        PeekToggle.IsChecked = s.Peek;
        BubbleToggle.IsChecked = s.Bubble;
        AutoHideToggle.IsChecked = s.AutoHide;
        CityBox.Text = s.WeatherCity ?? "";
        MicToggle.IsChecked = s.MicConnector;
        MiniToggle.IsChecked = s.MiniIslands;
        UrgentToggle.IsChecked = s.UrgentEverywhere;
        UpdateRebootToggle.IsChecked = s.WindowsUpdateConnector;
        ServersToggle.IsChecked = s.ServersConnector;
        GitHubToggle.IsChecked = s.GitHubConnector;
        ServersBox.Text = s.Servers ?? "";
        ReposBox.Text = s.GitHubRepos ?? "";
        TokenStatus.Text = string.IsNullOrEmpty(s.GitHubTokenProtected) ? "Sin token: solo repos públicos." : "Token guardado. Para quitarlo, guarda la caja vacía.";
        IcsBox.Text = s.MeetingsIcsUrl ?? "";
        foreach (RadioButton opt in ScreenOptions.Children)
            opt.IsChecked = (string)opt.Tag == s.Screen;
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

    // Principal, Donde trabajas y una opcion por cada pantalla extra
    // los atajos que si quedaron (si otra app tenia uno se uso el siguiente)
    void BuildHotkeys()
    {
        var rows = new (StackPanel Panel, int Id, string Default)[]
        {
            (KeysToggle, IslandWindow.HotkeyToggleExpand, "Ctrl+Alt+Espacio"),
            (KeysHide, IslandWindow.HotkeyToggleHidden, "Ctrl+Alt+D"),
            (KeysSettings, IslandWindow.HotkeySettings, "Ctrl+Alt+,"),
            (KeysMic, IslandWindow.HotkeyMic, "Ctrl+Alt+M"),
            (KeysColor, IslandWindow.HotkeyColor, "Ctrl+Alt+C"),
        };
        var moved = new List<string>();
        foreach (var (panel, id, def) in rows)
        {
            panel.Children.Clear();
            var text = Hotkeys.Text(id);
            if (text is null)
            {
                panel.Children.Add(new TextBlock { Text = "Ocupado por otra app", Style = (Style)FindResource("RowDesc"), VerticalAlignment = VerticalAlignment.Center });
                moved.Add(def);
                continue;
            }
            if (text != def) moved.Add(def);
            foreach (var key in text.Split('+'))
                panel.Children.Add(new Border { Style = (Style)FindResource("KeyChip"), Child = new TextBlock { Text = key, Style = (Style)FindResource("KeyText") } });
        }
        HotkeysNote.Text = moved.Count == 0 ? "" :
            $"{string.Join(", ", moved)} ya lo usa otra app (por ejemplo Cronos), así que Delos usa el que ves arriba. Al reiniciar Delos vuelve a intentar el original.";
    }

    void BuildScreenOptions()
    {
        ScreenOptions.Children.Clear();
        var options = new List<(string Label, string Value)> { ("Principal", "primary"), ("Donde trabajas", "active") };
        var screens = System.Windows.Forms.Screen.AllScreens;
        for (var i = 0; i < screens.Length; i++)
            if (!screens[i].Primary) options.Add(($"Pantalla {i + 1}", screens[i].DeviceName));

        foreach (var (label, value) in options)
        {
            var rb = new RadioButton { Content = label, Tag = value, GroupName = "Screen", Style = (Style)FindResource("Segment") };
            rb.Checked += (_, _) => { if (!_loading) SettingsService.Update(x => x.Screen = value); };
            ScreenOptions.Children.Add(rb);
        }
    }

    void OnDisplaysChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        BuildScreenOptions();
        LoadValues();
    });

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
        s.OsdConnector = OsdToggle.IsChecked == true;
        s.BatteryConnector = BatteryToggle.IsChecked == true;
        s.NetworkConnector = NetworkToggle.IsChecked == true;
        s.ScreenshotConnector = ScreenshotToggle.IsChecked == true;
        s.ClipboardConnector = ClipboardToggle.IsChecked == true;
        s.CapsLockConnector = CapsToggle.IsChecked == true;
        s.PerformanceConnector = PerformanceToggle.IsChecked == true;
        s.WeatherConnector = WeatherToggle.IsChecked == true;
        s.MicConnector = MicToggle.IsChecked == true;
        s.WindowsUpdateConnector = UpdateRebootToggle.IsChecked == true;
        s.ServersConnector = ServersToggle.IsChecked == true;
        s.GitHubConnector = GitHubToggle.IsChecked == true;
    });

    void IslandBehavior_Click(object sender, RoutedEventArgs e) => SettingsService.Update(s =>
    {
        s.Peek = PeekToggle.IsChecked == true;
        s.Bubble = BubbleToggle.IsChecked == true;
        s.AutoHide = AutoHideToggle.IsChecked == true;
    });

    void VisualizerToggle_Click(object sender, RoutedEventArgs e) =>
        SettingsService.Update(s => s.Visualizer = VisualizerToggle.IsChecked == true);

    void MultiMonitor_Click(object sender, RoutedEventArgs e) => SettingsService.Update(s =>
    {
        s.MiniIslands = MiniToggle.IsChecked == true;
        s.UrgentEverywhere = UrgentToggle.IsChecked == true;
    });

    void SaveServers_Click(object sender, RoutedEventArgs e)
    {
        var list = Connectors.ServersConnector.Parse(ServersBox.Text);
        SettingsService.Update(s => s.Servers = list.Length == 0 ? null : string.Join(", ", list));
        ServersBox.Text = SettingsService.Current.Servers ?? "";
        ServersStatus.Text = list.Length == 0 ? "Sin servidores." : $"Revisando {list.Length} cada 30 s. Avisa tras dos fallas seguidas.";
    }

    async void SaveRepos_Click(object sender, RoutedEventArgs e)
    {
        var list = Connectors.ServersConnector.Parse(ReposBox.Text).Where(r => r.Contains('/')).ToArray();
        SettingsService.Update(s => s.GitHubRepos = list.Length == 0 ? null : string.Join(", ", list));
        ReposBox.Text = SettingsService.Current.GitHubRepos ?? "";
        if (list.Length == 0)
        {
            ReposStatus.Text = "Sin repositorios.";
            return;
        }
        ReposStatus.Text = "Guardado. Se revisa cada 45 s…";
        await Task.Delay(TimeSpan.FromSeconds(3));
        ReposStatus.Text = Connectors.GitHubConnector.LastError ?? $"Siguiendo {list.Length} repositorio(s).";
    }

    void SaveToken_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.GitHubToken = TokenBox.Password;
        TokenBox.Clear();
        TokenStatus.Text = SettingsService.GitHubToken is null ? "Token quitado: solo repos públicos." : "Token guardado (cifrado con tu cuenta de Windows).";
    }

    async void SaveCity_Click(object sender, RoutedEventArgs e)
    {
        var city = CityBox.Text.Trim();
        SettingsService.Update(s => s.WeatherCity = city.Length == 0 ? null : city);
        if (!SettingsService.Current.WeatherConnector)
        {
            CityStatus.Text = "Guardada. Prende el clima para verlo en la isla.";
            return;
        }

        CityStatus.Text = "Buscando el clima…";
        // el conector vuelve a buscar al cambiar el ajuste; se espera un poco para mostrar el resultado
        await Task.Delay(TimeSpan.FromSeconds(4));
        CityStatus.Text = Connectors.WeatherConnector.Temp is { } t
            ? $"{Connectors.WeatherConnector.Place}: {t:0}°"
            : Connectors.WeatherConnector.Status ?? "No se encontró la ciudad; prueba con otro nombre.";
    }

    async void SaveIcs_Click(object sender, RoutedEventArgs e)
    {
        var url = IcsBox.Text.Trim();
        SettingsService.Update(s => s.MeetingsIcsUrl = url.Length == 0 ? null : url);
        if (url.Length == 0)
        {
            IcsStatus.Text = "Sin enlace: solo se usa Outlook clásico.";
            return;
        }

        IcsStatus.Text = "Revisando el calendario…";
        // el conector baja el .ics al cambiar el ajuste; se espera un poco para mostrar el resultado
        await Task.Delay(TimeSpan.FromSeconds(4));
        IcsStatus.Text = Connectors.MeetingsConnector.LastIcsError is { } err
            ? $"No se pudo leer: {err}"
            : "Listo. Se revisa cada 10 minutos.";
    }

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
