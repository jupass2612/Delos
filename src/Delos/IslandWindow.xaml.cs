using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Delos.Interop;
using Delos.Dialogs;
using Delos.Services;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using static Delos.Interop.NativeMethods;

namespace Delos;

public partial class IslandWindow : Window
{
    enum IslandState { Idle, Activity, Expanded }

    const int HotkeyToggleExpand = 1;
    const int HotkeyToggleHidden = 2;
    const int HotkeySettings = 3;

    // tamaños de cada estado
    static readonly Size IdleSize = new(132, 34);
    static readonly Size ActivitySize = new(380, 40);
    const double ExpandedWidth = 420;

    public static readonly DependencyProperty PillRadiusProperty = DependencyProperty.Register(
        nameof(PillRadius), typeof(double), typeof(IslandWindow),
        new PropertyMetadata(17d, (d, e) => ((IslandWindow)d).Pill.CornerRadius = new CornerRadius((double)e.NewValue)));

    public double PillRadius
    {
        get => (double)GetValue(PillRadiusProperty);
        set => SetValue(PillRadiusProperty, value);
    }

    readonly MediaService _media;
    readonly ActivityStore _store;
    readonly UpdateService _updates;
    readonly TimerService _timerSvc;

    // el timer de dwell solo corre mientras el cursor esta encima
    readonly DispatcherTimer _dwellTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    // vigila el cursor solo mientras esta expandida, para saber cuando cerrar
    readonly DispatcherTimer _expandedWatch = new() { Interval = TimeSpan.FromMilliseconds(100) };

    // solo corre mientras la isla esta escondida por pantalla completa
    readonly DispatcherTimer _fullscreenWatch = new() { Interval = TimeSpan.FromSeconds(2) };

    IslandState _state = IslandState.Idle;
    IntPtr _hwnd;
    bool _clickThrough;
    bool _userHidden;
    bool _fullscreenHidden;
    DateTime _dwellStart;
    DateTime _lastOverPill;

    // se guarda la referencia para que el GC no se lleve el callback
    WinEventProc? _foregroundProc;
    IntPtr _foregroundHook;

    // App lo usa para el icono de la bandeja
    public ContextMenu Menu => IslandMenu;

    public IslandWindow(MediaService media, ActivityStore store, UpdateService updates, TimerService timer)
    {
        _media = media;
        _store = store;
        _updates = updates;
        _timerSvc = timer;
        _timerSvc.StateChanged += () => TimerStopMenu.Visibility = _timerSvc.Running ? Visibility.Visible : Visibility.Collapsed;

        InitializeComponent();
        ActivitiesList.ItemsSource = _store.Items;

        _media.Changed += () => Dispatcher.BeginInvoke(new Action(Refresh));
        _store.Changed += Refresh;

        _dwellTimer.Tick += DwellTick;
        _expandedWatch.Tick += ExpandedWatchTick;
        _fullscreenWatch.Tick += (_, _) => CheckFullscreen();

        BuildThemeMenu();

        // tooltips centrados abajo del boton
        PrevBtn.ToolTip = CenteredTip("Anterior");
        PlayBtn.ToolTip = CenteredTip("Reproducir");
        NextBtn.ToolTip = CenteredTip("Siguiente");
        _updates.StateChanged += () => Dispatcher.BeginInvoke(new Action(UpdateUpdateMenu));
        UpdateUpdateMenu();
        ThemeService.Changed += OnThemeChanged;
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(CheckFullscreen));
        OnThemeChanged(ThemeService.Current);

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            PositionWindow();
            Refresh();
            SetState(ResolveCompactState(), force: true);
        };
        Closed += OnClosed;

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        // al pasar a una pantalla con otro DPI, WPF cambia el tamaño: se vuelve a centrar
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(PositionWindow));
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(PositionWindow));
    }

    // ---------- arranque / win32 ----------

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;

        // fuera de alt+tab y sin robar el foco
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotKey(_hwnd, HotkeyToggleExpand, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE);
        RegisterHotKey(_hwnd, HotkeyToggleHidden, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_D);
        RegisterHotKey(_hwnd, HotkeySettings, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_OEM_COMMA);

        // cada que cambia la ventana activa revisamos si hay pantalla completa
        _foregroundProc = (_, _, _, _, _, _, _) => OnForegroundChanged();
        _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY) return IntPtr.Zero;

        switch (wParam.ToInt32())
        {
            case HotkeyToggleExpand:
                if (_userHidden) { _userHidden = false; UpdateVisibility(); }
                if (_state == IslandState.Expanded) SetState(ResolveCompactState());
                else Expand(grace: TimeSpan.FromSeconds(3));
                handled = true;
                break;
            case HotkeySettings:
                SettingsWindow.Open(_updates);
                handled = true;
                break;
            case HotkeyToggleHidden:
                ToggleHidden();
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        ThemeService.Changed -= OnThemeChanged;
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        UnregisterHotKey(_hwnd, HotkeyToggleExpand);
        UnregisterHotKey(_hwnd, HotkeyToggleHidden);
        UnregisterHotKey(_hwnd, HotkeySettings);
    }

    void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(PositionWindow));

    // pantalla de la ultima ventana en la que trabajaste (modo "donde trabajas")
    System.Windows.Forms.Screen? _activeScreen;

    System.Windows.Forms.Screen TargetScreen()
    {
        var mode = SettingsService.Current.Screen;
        var all = System.Windows.Forms.Screen.AllScreens;
        var primary = System.Windows.Forms.Screen.PrimaryScreen ?? all[0];
        return mode switch
        {
            "primary" or null or "" => primary,
            "active" => _activeScreen is { } a && all.Any(x => x.DeviceName == a.DeviceName) ? a : primary,
            _ => all.FirstOrDefault(x => x.DeviceName == mode) ?? primary,
        };
    }

    // arriba al centro de la pantalla elegida; en pixeles fisicos por si cada pantalla tiene otro DPI
    void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        var b = TargetScreen().Bounds;
        var widthPx = (int)Math.Round(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        SetWindowPos(_hwnd, IntPtr.Zero, b.Left + (b.Width - widthPx) / 2, b.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // al cambiar de ventana: pantalla completa y, en modo "donde trabajas", a que pantalla moverse
    void OnForegroundChanged()
    {
        if (SettingsService.Current.Screen == "active" && ForegroundScreen() is { } scr && scr.DeviceName != _activeScreen?.DeviceName)
        {
            _activeScreen = scr;
            PositionWindow();
        }
        CheckFullscreen();
    }

    // pantalla de la ventana activa, sin contar Delos ni el escritorio
    static System.Windows.Forms.Screen? ForegroundScreen()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || IsOwnOrShell(fg)) return null;
        return System.Windows.Forms.Screen.FromHandle(fg);
    }

    static bool IsOwnOrShell(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return true;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        return cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    // ---------- visibilidad ----------

    void CheckFullscreen()
    {
        _fullscreenHidden = SettingsService.Current.HideOnFullscreen && ForegroundIsFullscreen(_hwnd);
        UpdateVisibility();

        // mientras este escondida se revisa cada 2 s, por si la app sale de pantalla completa sin cambiar de ventana
        if (_fullscreenHidden) _fullscreenWatch.Start();
        else _fullscreenWatch.Stop();
    }

    // Windows a veces dice "ocupado" sin que haya pantalla completa, por eso se revisa la ventana misma
    static bool ForegroundIsFullscreen(IntPtr islandHwnd)
    {
        if (SHQueryUserNotificationState(out var s) == 0 && s is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE)
            return true;

        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || IsOwnOrShell(fg)) return false;

        // un video en pantalla completa en el otro monitor no esconde la isla
        if (MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST) != MonitorFromWindow(islandHwnd, MONITOR_DEFAULTTONEAREST)) return false;

        if (!GetWindowRect(fg, out var r)) return false;
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST), ref info)) return false;

        // una ventana maximizada no tapa la barra de tareas; pantalla completa si
        var m = info.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }
    void ToggleHidden()
    {
        _userHidden = !_userHidden;
        UpdateVisibility();
    }

    void UpdateVisibility()
    {
        var hide = _userHidden || _fullscreenHidden;
        if (hide && IsVisible)
        {
            EndDodge();
            _expandedWatch.Stop();
            Hide();
        }
        else if (!hide && !IsVisible)
        {
            Show();
            SetState(ResolveCompactState(), force: true);
        }
    }

    // ---------- esquivar / hover con intencion ----------

    void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_state == IslandState.Expanded || _dwellTimer.IsEnabled) return;
        StartDodge();
    }

    // la isla se vuelve transparente a clics para no tapar pestañas o botones
    // si el cursor se queda quieto encima, entonces si se abre
    void StartDodge()
    {
        _dwellStart = DateTime.UtcNow;
        SetClickThrough(true);
        FadePill(Settings.DodgeOpacity);
        _dwellTimer.Start();
    }

    void DwellTick(object? sender, EventArgs e)
    {
        if (!CursorOverPill())
        {
            EndDodge();
            return;
        }

        if ((DateTime.UtcNow - _dwellStart).TotalMilliseconds >= SettingsService.DwellMs)
        {
            EndDodge();
            Expand(grace: TimeSpan.Zero);
        }
    }

    // grace: tiempo que aguanta abierta aunque el cursor no este encima (para el atajo)
    void Expand(TimeSpan grace)
    {
        _lastOverPill = DateTime.UtcNow + grace;
        SetState(IslandState.Expanded);
        _expandedWatch.Start();
    }

    void ExpandedWatchTick(object? sender, EventArgs e)
    {
        if (_state != IslandState.Expanded)
        {
            _expandedWatch.Stop();
            return;
        }

        var now = DateTime.UtcNow;
        if (CursorOverPill() || Pill.ContextMenu?.IsOpen == true)
        {
            if (now > _lastOverPill) _lastOverPill = now;
            return;
        }

        if ((now - _lastOverPill).TotalMilliseconds >= Settings.CollapseDelayMs)
        {
            _expandedWatch.Stop();
            SetState(ResolveCompactState());
        }
    }

    void EndDodge()
    {
        _dwellTimer.Stop();
        SetClickThrough(false);
        FadePill(1);
    }

    bool CursorOverPill()
    {
        if (!GetCursorPos(out var p) || PresentationSource.FromVisual(Pill) is null) return false;
        var local = Pill.PointFromScreen(new Point(p.X, p.Y));
        const double slack = 4;
        return local.X >= -slack && local.Y >= -slack
            && local.X <= Pill.ActualWidth + slack && local.Y <= Pill.ActualHeight + slack;
    }

    void SetClickThrough(bool on)
    {
        if (_clickThrough == on || _hwnd == IntPtr.Zero) return;
        _clickThrough = on;
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
    }

    // ---------- estados y animaciones ----------

    IslandState ResolveCompactState() =>
        _store.Items.Count > 0 || (_media.HasSession && _media.IsPlaying)
            ? IslandState.Activity
            : IslandState.Idle;

    void SetState(IslandState next, bool force = false)
    {
        if (next == _state && !force) return;
        _state = next;

        switch (next)
        {
            case IslandState.Idle:
                Morph(IdleSize.Width, IdleSize.Height, IdleSize.Height / 2);
                ShowView(IdleView);
                break;
            case IslandState.Activity:
                Morph(ActivitySize.Width, ActivitySize.Height, ActivitySize.Height / 2);
                ShowView(ActivityView);
                break;
            case IslandState.Expanded:
                Morph(ExpandedWidth, ExpandedHeight(), 20);
                ShowView(ExpandedView);
                break;
        }
    }

    double ExpandedHeight()
    {
        var hasMedia = _media.HasSession;
        var n = Math.Min(_store.Items.Count, Settings.VisibleActivities);

        double h = 28 + 2; // margen + borde
        if (hasMedia) h += 64;
        if (hasMedia && n > 0) h += 25;
        // filas visibles; las que traen botones miden 40 mas
        h += _store.Items.Take(n).Sum(a => a.HasActions ? 88 : 48);
        if (!hasMedia && n == 0) h += 36;
        return h;
    }

    void Morph(double width, double height, double radius)
    {
        var duration = TimeSpan.FromMilliseconds(Settings.MorphMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();

        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(width, duration) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(height, duration) { EasingFunction = ease });
        BeginAnimation(PillRadiusProperty, new DoubleAnimation(radius, duration) { EasingFunction = ease });
    }

    void ShowView(FrameworkElement view)
    {
        foreach (var v in new FrameworkElement[] { IdleView, ActivityView, ExpandedView })
        {
            var visible = v == view;
            v.IsHitTestVisible = visible && v == ExpandedView;
            // al salir se va rapido, al entrar espera un poco a que la pildora crezca
            var anim = new DoubleAnimation(visible ? 1 : 0, TimeSpan.FromMilliseconds(Settings.FadeMs))
            {
                BeginTime = visible ? TimeSpan.FromMilliseconds(Settings.MorphMs / 3) : TimeSpan.Zero
            };
            v.BeginAnimation(OpacityProperty, anim);
        }
    }

    void FadePill(double to) =>
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)));

    // ---------- contenido ----------

    void Refresh()
    {
        var top = _store.Top;
        var playing = _media.HasSession && _media.IsPlaying;

        // vista compacta: manda la actividad mas reciente, si no la musica
        if (top is not null)
        {
            SetArt(ActArt, top.Art);
            ActGlyph.Text = top.GlyphText;
            ActGlyph.Visibility = top.HasArt ? Visibility.Collapsed : Visibility.Visible;
            ActTitle.Text = top.Title;
            ActSubtitle.Text = top.Subtitle ?? "";
            ActProgress.Visibility = top.HasProgress ? Visibility.Visible : Visibility.Collapsed;
            ActProgress.Value = top.ProgressValue;
            ActPercent.Text = top.PercentText;
            ActPercent.Visibility = top.HasProgress ? Visibility.Visible : Visibility.Collapsed;
            ActState.Visibility = Visibility.Collapsed;
            SetDanger(top.IsDanger);
        }
        else if (playing)
        {
            SetDanger(false);
            SetArt(ActArt, _media.Art);
            ActGlyph.Text = Glyphs.Music;
            ActGlyph.Visibility = _media.Art is null ? Visibility.Visible : Visibility.Collapsed;
            ActTitle.Text = _media.Title ?? "Reproduciendo";
            ActSubtitle.Text = _media.Artist ?? "";
            ActProgress.Visibility = Visibility.Collapsed;
            ActPercent.Visibility = Visibility.Collapsed;
            ActState.Text = Glyphs.Volume;
            ActState.Visibility = Visibility.Visible;
        }

        // vista expandida
        MediaCard.Visibility = _media.HasSession ? Visibility.Visible : Visibility.Collapsed;
        if (_media.HasSession)
        {
            MediaTitle.Text = _media.Title ?? "Sin título";
            MediaArtist.Text = _media.Artist ?? "";
            SetArt(MediaArt, _media.Art);
            PlayPauseGlyph.Text = _media.IsPlaying ? Glyphs.Pause : Glyphs.Play;
            if (PlayBtn.ToolTip is ToolTip tip) tip.Content = _media.IsPlaying ? "Pausar" : "Reproducir";
        }

        var n = _store.Items.Count;
        Divider.Visibility = _media.HasSession && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActivitiesHost.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = !_media.HasSession && n == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_state == IslandState.Expanded) Morph(ExpandedWidth, ExpandedHeight(), 20);
        else SetState(ResolveCompactState());
    }

    // vencidas y privacidad: chip y subtitulo en rojo
    void SetDanger(bool danger)
    {
        ActChip.SetResourceReference(Border.BackgroundProperty, danger ? "DangerChip" : "IslandChip");
        ActGlyph.SetResourceReference(TextBlock.ForegroundProperty, danger ? "Danger" : "IconBrush");
        ActSubtitle.SetResourceReference(TextBlock.ForegroundProperty, danger ? "Danger" : "TextSecondary");
    }

    // boton de una actividad en la lista
    void ActivityAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Models.ActionView av })
            _store.InvokeAction(av.ActivityId, av.Action.Id);
    }

    static void SetArt(Border target, ImageSource? source)
    {
        target.Background = source is null ? null : new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        target.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- temas ----------

    void BuildThemeMenu()
    {
        foreach (var t in ThemeService.All)
        {
            var item = new MenuItem { Header = t.Name, Tag = t, Icon = ThemeSwatch(t) };
            item.Click += (_, _) => ThemeService.Apply(t);
            ThemeMenu.Items.Add(item);
        }
    }

    // dos circulos encimados: fondo del tema + acento
    static FrameworkElement ThemeSwatch(IslandTheme t)
    {
        var bg = (Color)ColorConverter.ConvertFromString(t.Bg);
        var dark = bg.R + bg.G + bg.B < 384;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new Ellipse
        {
            Width = 12, Height = 12,
            Fill = new SolidColorBrush(bg),
            // los temas oscuros llevan borde para que se vea sobre el menu
            Stroke = dark ? new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x66)) : null,
            StrokeThickness = 1,
        });
        panel.Children.Add(new Ellipse
        {
            Width = 12, Height = 12, Margin = new Thickness(-4, 0, 0, 0),
            Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(t.Accent)),
        });
        return panel;
    }

    void OnThemeChanged(IslandTheme theme)
    {
        // palomita en el tema activo
        foreach (MenuItem item in ThemeMenu.Items)
            item.IsChecked = item.Tag == theme;

        // los temas claros llevan una sombra muy suave para separarse del fondo
        Pill.Effect = theme.Shadow
            ? new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.12, Color = Color.FromRgb(0x2D, 0x4F, 0x1E) }
            : null;
    }

    // ---------- botones y menu ----------

    void Prev_Click(object sender, RoutedEventArgs e) => _ = _media.PreviousAsync();
    void PlayPause_Click(object sender, RoutedEventArgs e) => _ = _media.PlayPauseAsync();
    void Next_Click(object sender, RoutedEventArgs e) => _ = _media.NextAsync();

    void UpdateUpdateMenu()
    {
        TitleMenuItem.InputGestureText = _updates.VersionText;
        ApplyUpdateMenu.Visibility = _updates.HasPending ? Visibility.Visible : Visibility.Collapsed;
        ApplyUpdateMenu.Header = $"Actualizar a v{_updates.PendingVersion}";
    }

    void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = _updates.CheckAsync(silent: false);

    void ApplyUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updates.PendingVersion is { } v && DelosDialog.ConfirmUpdate(v))
            _updates.ApplyNow();
    }

    void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string m } && int.TryParse(m, out var minutes)) _timerSvc.Start(minutes);
    }

    void TimerCustom_Click(object sender, RoutedEventArgs e)
    {
        if (DelosDialog.AskMinutes() is { } minutes) _timerSvc.Start(minutes);
    }

    void TimerStop_Click(object sender, RoutedEventArgs e) => _timerSvc.Stop();

    void Settings_Click(object sender, RoutedEventArgs e) => SettingsWindow.Open(_updates);

    void About_Click(object sender, RoutedEventArgs e) => DelosDialog.About(_updates.VersionText);

    static ToolTip CenteredTip(string text)
    {
        var tip = new ToolTip { Content = text, Placement = PlacementMode.Custom };
        // centrado y 10 px abajo (4 de margen de la sombra)
        tip.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new CustomPopupPlacement(new Point((target.Width - popup.Width) / 2, target.Height + 6), PopupPrimaryAxis.Horizontal)
        };
        return tip;
    }

    void HideMenu_Click(object sender, RoutedEventArgs e) => ToggleHidden();
    void ExitMenu_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
