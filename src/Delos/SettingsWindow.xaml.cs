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
        AboutVersion.Text = Loc.T($"{_updates.VersionText} · tema {ThemeService.Current.Name}");
        ApiStatusText.Text = Loc.T($"Escuchando en localhost:{Settings.ApiPort}");
        CurlText.Text = CurlExample;

        _updates.StateChanged += OnUpdatesChanged;
        ThemeService.Changed += OnThemeChanged;
        Hotkeys.Changed += OnHotkeysChanged;
        Closed += (_, _) =>
        {
            // si cierras mientras eliges uno, los atajos vuelven
            StopCapture();
            Hotkeys.Changed -= OnHotkeysChanged;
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
    // page: "atajos" abre directo en esa pagina
    public static void Open(UpdateService updates, string? page = null)
    {
        var fresh = _instance is null;
        _instance ??= new SettingsWindow(updates);
        if (page == "atajos") _instance.NavShortcuts.IsChecked = true;
        _instance.Show();
        // en la pantalla donde estas (la del cursor), no siempre en la principal
        if (fresh) _instance.CenterOnCursorScreen();
        if (_instance.WindowState == WindowState.Minimized) _instance.WindowState = WindowState.Normal;
        _instance.Activate();
    }

    void CenterOnCursorScreen()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Interop.NativeMethods.GetWindowRect(hwnd, out var r)) return;
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        Interop.NativeMethods.SetWindowPos(hwnd, IntPtr.Zero,
            area.Left + Math.Max(0, (area.Width - w) / 2), area.Top + Math.Max(0, (area.Height - h) / 2), 0, 0,
            Interop.NativeMethods.SWP_NOSIZE | Interop.NativeMethods.SWP_NOZORDER | Interop.NativeMethods.SWP_NOACTIVATE);
    }

    // atajos (los que de verdad quedaron) y gestos del mouse
    void BuildAboutShortcuts()
    {
        AboutShortcuts.Children.Clear();
        var rows = Hotkeys.All.Select(a => (Keys: Hotkeys.ActiveText(a.Id) ?? "—", What: Loc.T(a.Name))).ToList();
        rows.AddRange(new[]
        {
            (Loc.T("Cursor quieto encima"), Loc.T("Abre la isla")),
            (Loc.T("Clic derecho"), Loc.T("Menú: tema, temporizador, contraseña, Ajustes")),
            (Loc.T("Arrastrar archivos a la isla"), Loc.T("Los guarda en la bandeja")),
            (Loc.T("Rueda sobre el volumen"), Loc.T("Sube o baja de 2 en 2; encima de una app, solo esa")),
            ("Win+Shift+S", Loc.T("Captura con miniatura, Guardar y Abrir")),
            (Loc.T("Borde de arriba"), Loc.T("Saca la isla en modo oculto")),
        });
        foreach (var (keys, what) in rows)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var k = new TextBlock { Text = keys, FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 16, 0) };
            k.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var w = new TextBlock { Text = what, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            w.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            Grid.SetColumn(w, 1);
            g.Children.Add(k);
            g.Children.Add(w);
            AboutShortcuts.Children.Add(g);
        }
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
        LangEs.IsChecked = Loc.En == false;
        LangEn.IsChecked = Loc.En;
        Pass16.IsChecked = s.PasswordLength == 16;
        Pass20.IsChecked = s.PasswordLength is not (16 or 24 or 32);
        Pass24.IsChecked = s.PasswordLength == 24;
        Pass32.IsChecked = s.PasswordLength == 32;
        PassSymbolsToggle.IsChecked = s.PasswordSymbols;
        PassAmbiguousToggle.IsChecked = s.PasswordAvoidAmbiguous;
        UpdatePasswordInfo();
        SizeSmall.IsChecked = s.IslandSize == "chica";
        SizeNormal.IsChecked = s.IslandSize is not ("chica" or "grande");
        SizeLarge.IsChecked = s.IslandSize == "grande";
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
        TokenStatus.Text = Loc.T(string.IsNullOrEmpty(s.GitHubTokenProtected) ? "Sin token: solo repos públicos." : "Token guardado. Para quitarlo, guarda la caja vacía.");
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
    // ---------- atajos ----------

    // la accion que esta esperando su combinacion nueva
    Hotkeys.Action? _capturing;
    // resultado del ultimo cambio, se ensena en su fila
    (int Id, string Text, bool Bad)? _hotkeyMessage;

    void BuildHotkeys()
    {
        HotkeyRows.Children.Clear();
        var moved = new List<string>();
        var all = Hotkeys.All;
        for (var i = 0; i < all.Length; i++)
        {
            var a = all[i];
            var status = Hotkeys.StatusOf(a.Id);
            var custom = Hotkeys.Custom(a.Key);
            if (status == Hotkeys.Status.Fallback) moved.Add(a.Defaults[0].Text);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // nombre y, abajo, el estado
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(new TextBlock { Text = Loc.T(a.Name), Style = (Style)FindResource("RowTitle") });
            var (note, bad) = _hotkeyMessage is { } m && m.Id == a.Id ? (m.Text, m.Bad)
                : _capturing == a ? ("Presiona la combinación · Esc cancela · Supr lo quita. Si no pasa nada, otra app ya la tiene", false)
                : status switch
                {
                    Hotkeys.Status.Taken => ("Otra app ya lo usa: elige otro", true),
                    Hotkeys.Status.Fallback => ($"{a.Defaults[0].Text} lo usa otra app; se usa este", false),
                    Hotkeys.Status.Off => ("Sin atajo", false),
                    _ => (custom == null ? "" : "Personalizado", false),
                };
            if (note.Length > 0)
            {
                var desc = new TextBlock { Text = Loc.T(note), Style = (Style)FindResource("RowDesc") };
                if (bad) desc.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
                left.Children.Add(desc);
            }
            grid.Children.Add(left);

            // teclas
            var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var text = _capturing == a ? null : Hotkeys.Text(a.Id);
            if (_capturing == a)
                keys.Children.Add(Chip("…", accent: true));
            else if (text is null)
                keys.Children.Add(new TextBlock { Text = Loc.T("—"), Style = (Style)FindResource("RowDesc"), VerticalAlignment = VerticalAlignment.Center });
            else
                foreach (var k in SplitKeys(text)) keys.Children.Add(Chip(k, accent: false));
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            // botones: cambiar / cancelar y regresar al de fabrica
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var change = new Button { Content = _capturing == a ? "Cancelar" : "Cambiar", Style = (Style)FindResource("SecondaryButton") };
            change.Click += (_, _) => { if (_capturing == a) StopCapture(); else StartCapture(a); };
            buttons.Children.Add(change);
            if (custom != null && _capturing != a)
            {
                var reset = new Button { Content = Loc.T("↺"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(6, 0, 0, 0), ToolTip = Loc.T("Regresar al de fábrica") };
                reset.Click += (_, _) => SetHotkey(a, null);
                buttons.Children.Add(reset);
            }
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);

            var row = new Border { Style = (Style)FindResource("Row"), Child = grid };
            if (i == all.Length - 1) row.BorderThickness = new Thickness(0);
            HotkeyRows.Children.Add(row);
        }

        // cada fila ya dice cual se movio; aqui solo va una linea general
        HotkeysNote.Text = moved.Count == 0 ? "" : Loc.T("Los que dicen «lo usa otra app» se cambiaron solos para no chocar. Puedes elegir otro con Cambiar.");
    }

    // "Ctrl+Alt+Shift+," -> Ctrl, Alt, Shift, ","  (el "+" como tecla tambien)
    static IEnumerable<string> SplitKeys(string text)
    {
        var parts = text.Split('+').ToList();
        if (text.EndsWith("++")) { parts.RemoveAll(p => p.Length == 0); parts.Add("+"); }
        return parts.Where(p => p.Length > 0);
    }

    Border Chip(string key, bool accent)
    {
        var t = new TextBlock { Text = key, Style = (Style)FindResource("KeyText") };
        var b = new Border { Style = (Style)FindResource("KeyChip"), Child = t };
        if (accent) b.SetResourceReference(Border.BorderBrushProperty, "Accent");
        return b;
    }

    void OnHotkeysChanged() => Dispatcher.BeginInvoke(new Action(() => { if (_capturing is null) BuildHotkeys(); }));

    void StartCapture(Hotkeys.Action a)
    {
        _capturing = a;
        _hotkeyMessage = null;
        // se sueltan los de Delos para que la combinacion llegue aqui y no dispare la accion
        Hotkeys.Suspend();
        Activate();
        Focus();
        BuildHotkeys();
    }

    void StopCapture()
    {
        if (_capturing is null) return;
        _capturing = null;
        Hotkeys.Resume();
        BuildHotkeys();
    }

    // null = de fabrica, "" = sin atajo
    void SetHotkey(Hotkeys.Action a, string? value)
    {
        _capturing = null;
        SettingsService.Update(s =>
        {
            s.Hotkeys ??= new Dictionary<string, string>();
            if (value is null) s.Hotkeys.Remove(a.Key);
            else s.Hotkeys[a.Key] = value;
        });
        Hotkeys.Resume();
        var status = Hotkeys.StatusOf(a.Id);
        _hotkeyMessage = value == "" ? (a.Id, "Sin atajo", false)
            : status == Hotkeys.Status.Taken ? (a.Id, "Otra app ya lo usa: elige otro", true)
            : (a.Id, "Listo", false);
        BuildHotkeys();
    }

    // la combinacion nueva llega aqui mientras se esta eligiendo
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturing is not { } a)
        {
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return; // falta la tecla principal

        if (mods == ModifierKeys.None && key == Key.Escape)
        {
            StopCapture();
            return;
        }
        if (mods == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            SetHotkey(a, "");
            return;
        }

        // con solo Shift o sin modificador se dispararia al escribir
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
        {
            _hotkeyMessage = (a.Id, "Debe llevar Ctrl, Alt o Win", true);
            BuildHotkeys();
            return;
        }

        var saved = Hotkeys.Save(mods, key);
        var combo = Hotkeys.Parse(saved);
        // que no choque con otro atajo de Delos
        var clash = Hotkeys.All.FirstOrDefault(o => o != a && Hotkeys.Text(o.Id) == combo?.Text && Hotkeys.StatusOf(o.Id) != Hotkeys.Status.Off);
        if (combo is null || clash is not null)
        {
            _hotkeyMessage = (a.Id, clash is null ? "Esa tecla no se puede usar" : $"Ya lo usa \"{clash.Name}\"", true);
            BuildHotkeys();
            return;
        }
        SetHotkey(a, saved);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // si te vas a otra ventana se cancela y los atajos vuelven
        StopCapture();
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
            var rb = new RadioButton { Content = Loc.T(label), Tag = value, GroupName = "Screen", Style = (Style)FindResource("Segment") };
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
        AboutVersion.Text = Loc.T($"{_updates.VersionText} · tema {t.Name}");
        LoadValues();
    }

    void OnUpdatesChanged() => Dispatcher.BeginInvoke(() =>
    {
        VersionText.Text = _updates.VersionText;
        ApplyUpdateBtn.Visibility = _updates.HasPending ? Visibility.Visible : Visibility.Collapsed;
        ApplyUpdateBtn.Content = Loc.T($"Actualizar a v{_updates.PendingVersion}");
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
        if (NavAbout.IsChecked == true) BuildAboutShortcuts();
        if (NavAbout.IsChecked == true)
            AboutUsage.Text = Loc.T("Consumo de Delos: " + UsageMonitor.Summary) +
                              (UsageMonitor.StartupSummary.Length > 0 ? "\n" + Loc.T(UsageMonitor.StartupSummary) : "");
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
        ServersStatus.Text = Loc.T(list.Length == 0 ? "Sin servidores." : $"Revisando {list.Length} cada 30 s. Avisa tras dos fallas seguidas.");
    }

    async void SaveRepos_Click(object sender, RoutedEventArgs e)
    {
        var list = Connectors.ServersConnector.Parse(ReposBox.Text).Where(r => r.Contains('/')).ToArray();
        SettingsService.Update(s => s.GitHubRepos = list.Length == 0 ? null : string.Join(", ", list));
        ReposBox.Text = SettingsService.Current.GitHubRepos ?? "";
        if (list.Length == 0)
        {
            ReposStatus.Text = Loc.T("Sin repositorios.");
            return;
        }
        ReposStatus.Text = Loc.T("Guardado. Se revisa cada 45 s…");
        await Task.Delay(TimeSpan.FromSeconds(3));
        ReposStatus.Text = Loc.T(Connectors.GitHubConnector.LastError ?? $"Siguiendo {list.Length} repositorio(s).");
    }

    void SaveToken_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.GitHubToken = TokenBox.Password;
        TokenBox.Clear();
        TokenStatus.Text = Loc.T(SettingsService.GitHubToken is null ? "Token quitado: solo repos públicos." : "Token guardado (cifrado con tu cuenta de Windows).");
    }

    async void SaveCity_Click(object sender, RoutedEventArgs e)
    {
        var city = CityBox.Text.Trim();
        SettingsService.Update(s => s.WeatherCity = city.Length == 0 ? null : city);
        if (!SettingsService.Current.WeatherConnector)
        {
            CityStatus.Text = Loc.T("Guardada. Prende el clima para verlo en la isla.");
            return;
        }

        CityStatus.Text = Loc.T("Buscando el clima…");
        // el conector vuelve a buscar al cambiar el ajuste; se espera un poco para mostrar el resultado
        await Task.Delay(TimeSpan.FromSeconds(4));
        CityStatus.Text = Connectors.WeatherConnector.Temp is { } t
            ? $"{Connectors.WeatherConnector.Place}: {t:0}°"
            : Loc.T(Connectors.WeatherConnector.Status ?? "No se encontró la ciudad; prueba con otro nombre.");
    }

    async void SaveIcs_Click(object sender, RoutedEventArgs e)
    {
        var url = IcsBox.Text.Trim();
        SettingsService.Update(s => s.MeetingsIcsUrl = url.Length == 0 ? null : url);
        if (url.Length == 0)
        {
            IcsStatus.Text = Loc.T("Sin enlace: solo se usa Outlook clásico.");
            return;
        }

        IcsStatus.Text = Loc.T("Revisando el calendario…");
        // el conector baja el .ics al cambiar el ajuste; se espera un poco para mostrar el resultado
        await Task.Delay(TimeSpan.FromSeconds(4));
        IcsStatus.Text = Loc.T(Connectors.MeetingsConnector.LastIcsError is { } err
            ? $"No se pudo leer: {err}"
            : "Listo. Se revisa cada 10 minutos.");
    }

    // ---------- general ----------

    void OpenData_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppPaths.DataDir);
        OpenShell(AppPaths.DataDir);
    }

    void Restart_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).Restart();

    // el idioma se aplica al reiniciar (todas las ventanas se traducen al abrirse)
    void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string lang }) return;
        SettingsService.Update(s => s.Language = lang);
        LangNote.Text = (lang == "en") == Loc.En ? "" : lang == "en" ? "Applies after restarting Delos" : "Se aplica al reiniciar Delos";
        LangRestart.Visibility = LangNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- contraseñas ----------

    void PassLength_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string t } && int.TryParse(t, out var n) && SettingsService.Current.PasswordLength != n)
            SettingsService.Update(s => s.PasswordLength = n);
        UpdatePasswordInfo();
    }

    void PasswordOption_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.Update(s =>
        {
            s.PasswordSymbols = PassSymbolsToggle.IsChecked == true;
            s.PasswordAvoidAmbiguous = PassAmbiguousToggle.IsChecked == true;
        });
        UpdatePasswordInfo();
    }

    // que tan segura sale con lo elegido
    void UpdatePasswordInfo()
    {
        if (PasswordInfo is null) return;
        var s = SettingsService.Current;
        var o = new PasswordGenerator.Options(s.PasswordLength, s.PasswordSymbols, s.PasswordAvoidAmbiguous);
        var bits = PasswordGenerator.Bits(o);
        var keys = Hotkeys.ActiveText(Hotkeys.Password);
        PasswordInfo.Text = Loc.T($"{PasswordGenerator.Strength(bits)} ({bits} bits)") +
                            (keys is null ? "" : Loc.T($" · {keys} la genera y la copia"));
    }

    void Size_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string size } && SettingsService.Current.IslandSize != size)
            SettingsService.Update(s => s.IslandSize = size);
    }

    void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Delos-config-{DateTime.Now:yyyy-MM-dd}.json",
            Filter = "Configuración de Delos (*.json)|*.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            SettingsService.Export(dlg.FileName);
            ExportStatus.Text = Loc.T($"Guardada en {System.IO.Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex) { ExportStatus.Text = $"No se pudo guardar: {ex.Message}"; }
    }

    void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Configuración de Delos (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        var error = SettingsService.Import(dlg.FileName);
        if (error is not null)
        {
            ExportStatus.Text = error;
            return;
        }
        ThemeService.LoadSaved();
        LoadValues();
        BuildHotkeys();
        ExportStatus.Text = Loc.T("Listo: se cargó la configuración");
    }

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
            ApiStatusText.Text = Loc.T("La API no está disponible (¿puerto ocupado?)");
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
