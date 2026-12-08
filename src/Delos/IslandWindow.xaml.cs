using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Collections.Specialized;
using System.Diagnostics;
using Delos.Connectors;
using Delos.Interop;
using Delos.Dialogs;
using Delos.Services;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using static Delos.Interop.NativeMethods;

namespace Delos;

public partial class IslandWindow : Window
{
    // Osd: barra de volumen o brillo que se puede mover con el mouse
    enum IslandState { Idle, Activity, Osd, Expanded }

    const int HotkeyToggleExpand = Hotkeys.ToggleExpand;
    const int HotkeyToggleHidden = Hotkeys.ToggleHidden;
    const int HotkeySettings = Hotkeys.OpenSettings;
    const int HotkeyMic = Hotkeys.Mic;
    const int HotkeyColor = Hotkeys.Color;
    const int HotkeyPassword = Hotkeys.Password;

    // tamaños de cada estado
    static readonly Size IdleSize = new(132, 34);
    // la ventana mide 520; se deja aire para la sombra
    const double MaxExpandedHeight = 500;
    static readonly Size ActivitySize = new(380, 40);
    static readonly Size OsdSize = new(420, 56);
    const double ExpandedWidth = 440;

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

    // barritas de la musica (solo corre mientras se ven)
    // 15 cuadros por segundo: la ventana es transparente y redibujarla cuesta CPU
    readonly DispatcherTimer _vizTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(66) };
    readonly AudioMeter _meter = new();
    readonly double[] _bars = new double[4];
    readonly Random _rng = new();

    // bandeja: arrastrar hacia la isla y desde la isla
    bool _dragOver;
    bool _draggingOut;
    Point _dragStart;
    ShelfItem? _pressedTile;
    bool _pressedAll;

    // barra de volumen: sigue abierta mientras el cursor esta encima
    readonly DispatcherTimer _osdHover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    bool _syncingOsd;

    // barra de la cancion: solo corre con la isla abierta y algo sonando
    readonly DispatcherTimer _timelineTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _syncingTime;

    // modo oculto
    readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    // al terminar de encogerse la pildora, la ventana se encoge tambien
    readonly DispatcherTimer _fitTimer = new();
    bool _tucked;
    DateTime _lastNear;

    // calculadora: mientras escribes la isla si toma el teclado
    bool _keyboardOn;
    IntPtr _prevForeground;
    readonly ColorPicker _picker;
    readonly PasswordTool _passwords;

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
        // en la lista abierta no van volumen, brillo y avisos de 2 s
        ActivitiesList.ItemsSource = new System.Windows.Data.ListCollectionView(_store.Items)
        {
            Filter = o => o is Models.LiveActivity a && a.Kind != Models.ActivityKinds.Osd,
        };
        ShelfList.ItemsSource = ShelfService.Items;
        ClipList.ItemsSource = ClipboardHistoryConnector.Items;
        HistoryList.ItemsSource = HistoryService.Items;
        ColorsList.ItemsSource = ColorHistory.Items;
        ColorHistory.Items.CollectionChanged += (_, _) => RefreshExtras();
        HistoryService.Attach(_store);
        HistoryService.Changed += RefreshExtras;

        ShelfService.Items.CollectionChanged += (_, _) => RefreshExtras();
        ClipboardHistoryConnector.Items.CollectionChanged += (_, _) => RefreshExtras();
        CapsLockConnector.Changed += RefreshExtras;
        MicConnector.Changed += RefreshExtras;
        _picker = new ColorPicker(_store);
        _passwords = new PasswordTool(_store);
        Deactivated += (_, _) => DisableKeyboard();
        WeatherConnector.Changed += RefreshExtras;
        SystemMonitor.Sampled += RefreshStats;
        _vizTimer.Tick += VizTick;
        _edgeTimer.Tick += EdgeTick;
        _osdHover.Tick += OsdHoverTick;
        _timelineTimer.Tick += (_, _) => RefreshTimeline();
        _media.TimelineChanged += () => Dispatcher.BeginInvoke(new Action(RefreshTimeline));

        TabHome.ToolTip = CenteredTip(Loc.T("Inicio"));
        TabShelf.ToolTip = CenteredTip(Loc.T("Bandeja de archivos"));
        TabClip.ToolTip = CenteredTip(Loc.T("Portapapeles"));
        TabHistory.ToolTip = CenteredTip(Loc.T("Avisos que ya se fueron"));
        StatsText.ToolTip = CenteredTip(Loc.T("Procesador, memoria y temperatura"));
        AudioBtn.ToolTip = CenteredTip(Loc.T("Salida de audio"));
        OsdOutputBtn.ToolTip = CenteredTip(Loc.T("Salida de audio"));

        _media.Changed += () => Dispatcher.BeginInvoke(new Action(Refresh));
        _store.Changed += Refresh;

        _dwellTimer.Tick += DwellTick;
        _expandedWatch.Tick += ExpandedWatchTick;
        _fullscreenWatch.Tick += (_, _) => CheckFullscreen();

        BuildThemeMenu();

        // tooltips centrados abajo del boton
        PrevBtn.ToolTip = CenteredTip(Loc.T("Anterior"));
        PlayBtn.ToolTip = CenteredTip(Loc.T("Reproducir"));
        NextBtn.ToolTip = CenteredTip(Loc.T("Siguiente"));
        _updates.StateChanged += () => Dispatcher.BeginInvoke(new Action(UpdateUpdateMenu));
        UpdateUpdateMenu();
        ThemeService.Changed += OnThemeChanged;
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(CheckFullscreen));
        OnThemeChanged(ThemeService.Current);

        SourceInitialized += OnSourceInitialized;
        // primera vez que se dibuja: cuanto tardo en aparecer
        ContentRendered += (_, _) => UsageMonitor.MarkIsland();
        Loaded += (_, _) =>
        {
            PositionWindow();
            Refresh();
            SetState(ResolveCompactState(), force: true);
            ShowWelcome();
        };
        Closed += OnClosed;

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        // al pasar a una pantalla con otro DPI, WPF cambia el tamaño: se vuelve a centrar
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => { PositionWindow(); UpdateArtPixels(); }));
        _fitTimer.Tick += (_, _) =>
        {
            _fitTimer.Stop();
            FitWindow(_morphTarget.H, shrink: true);
        };
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(PositionWindow));
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(RefreshExtras));
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(ApplyAutoHide));
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(ApplyScale));
        ApplyScale();
    }

    // ---------- arranque / win32 ----------

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;

        // fuera de alt+tab y sin robar el foco
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotkeys();

        // cada que cambia la ventana activa revisamos si hay pantalla completa
        _foregroundProc = (_, _, _, _, _, _, _) => OnForegroundChanged();
        _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    // si otra app ya tiene un atajo de fabrica se usa el siguiente y se avisa una vez
    string _hotkeySig = "";

    void RegisterHotkeys()
    {
        var moved = Hotkeys.Apply(_hwnd);
        _hotkeySig = HotkeySignature();
        ApplyHotkeyTexts();
        Hotkeys.Changed += () => Dispatcher.BeginInvoke(new Action(ApplyHotkeyTexts));
        // al cambiar uno en Ajustes se registran de nuevo
        SettingsService.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            var sig = HotkeySignature();
            if (sig == _hotkeySig) return;
            _hotkeySig = sig;
            Hotkeys.Apply(_hwnd);
        }));

        if (moved.Count == 0) return;
        _store.UpsertLocal(new Models.ActivityRequest
        {
            Id = "delos-atajos",
            Title = "Otra app ya usa un atajo",
            Subtitle = string.Join(" · ", moved),
            Glyph = "E765",
            Source = "delos",
            Kind = Models.ActivityKinds.Info,
            Actions = new() { new() { Id = "ok", Label = "Entendido" }, new() { Id = "see", Label = "Cambiar atajos" } },
            Ttl = 0,
        }, action =>
        {
            if (action == "see") SettingsWindow.Open(_updates, "atajos");
        });
    }

    static string HotkeySignature() =>
        SettingsService.Current.Hotkeys is { } map ? string.Join("|", map.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")) : "";

    // menu y textos de ayuda con el atajo que si quedo
    void ApplyHotkeyTexts()
    {
        var open = Hotkeys.ActiveText(HotkeyToggleExpand);
        EmptyHint.Text = Loc.T(open is null ? "Sin actividades por ahora" : $"Sin actividades por ahora\n{open} abre y cierra la isla");
        MicMenu.InputGestureText = Hotkeys.ActiveText(HotkeyMic) ?? "";
        ColorMenu.InputGestureText = Hotkeys.ActiveText(HotkeyColor) ?? "";
        PasswordMenu.InputGestureText = Hotkeys.ActiveText(HotkeyPassword) ?? "";
        SettingsMenu.InputGestureText = Hotkeys.ActiveText(HotkeySettings) ?? "";
        HideMenuItem.InputGestureText = Hotkeys.ActiveText(HotkeyToggleHidden) ?? "";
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
            case HotkeyMic:
                MicConnector.Toggle();
                handled = true;
                break;
            case HotkeyColor:
                _picker.Start();
                handled = true;
                break;
            case HotkeyPassword:
                _passwords.Generate();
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
        Hotkeys.Release();
        _vizTimer.Stop();
        _meter.Dispose();
    }

    void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(PositionWindow));

    // pantalla de la ultima ventana en la que trabajaste (modo "donde trabajas")
    System.Windows.Forms.Screen? _activeScreen;

    // pantalla a la que se fue de visita desde una mini isla; al cerrarse regresa
    string? _visitScreen;

    // las mini islas van en las demas pantallas
    public string? CurrentScreen { get; private set; }
    public bool IsShowing => IsVisible;
    public bool UserHidden => _userHidden;
    public event Action? PlacementChanged;

    // la mini isla de otra pantalla pide abrir la completa ahi
    public void OpenOn(string deviceName)
    {
        if (_userHidden) return;
        _visitScreen = deviceName;
        PositionWindow();
        Expand(grace: TimeSpan.FromSeconds(1));
    }

    System.Windows.Forms.Screen TargetScreen()
    {
        var mode = SettingsService.Current.Screen;
        var all = System.Windows.Forms.Screen.AllScreens;
        var primary = System.Windows.Forms.Screen.PrimaryScreen ?? all[0];
        if (_visitScreen != null && all.FirstOrDefault(x => x.DeviceName == _visitScreen) is { } visit) return visit;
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
        var screen = TargetScreen();
        var b = screen.Bounds;
        if (CurrentScreen != screen.DeviceName)
        {
            CurrentScreen = screen.DeviceName;
            PlacementChanged?.Invoke();
        }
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
    internal static bool ForegroundIsFullscreen(IntPtr islandHwnd)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || IsOwnOrShell(fg)) return false;

        // solo cuenta si es en la misma pantalla: un video en el otro monitor no esconde esta isla
        var monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (monitor != MonitorFromWindow(islandHwnd, MONITOR_DEFAULTTONEAREST)) return false;

        // juegos y presentaciones que Windows ya reconoce
        if (SHQueryUserNotificationState(out var s) == 0 && s is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE)
            return true;

        if (!GetWindowRect(fg, out var r)) return false;
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;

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
            PlacementChanged?.Invoke();
        }
        else if (!hide && !IsVisible)
        {
            Show();
            SetState(ResolveCompactState(), force: true);
            PlacementChanged?.Invoke();
        }
    }

    // ---------- esquivar / hover con intencion ----------

    void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        // la barra de volumen no se esquiva: es para usarla; al pasar el cursor salen las apps
        if (_state == IslandState.Osd)
        {
            _osdHover.Start();
            OsdConnector.KeepAlive();
            ShowMixer();
            return;
        }
        if (_state == IslandState.Expanded || _dwellTimer.IsEnabled) return;
        StartDodge();
    }

    // la isla se vuelve transparente a clics para no tapar pestañas o botones
    // si el cursor se queda quieto encima, entonces si se abre
    void StartDodge()
    {
        _dwellStart = DateTime.UtcNow;
        SetClickThrough(true);
        Pill.BeginAnimation(OpacityProperty, DwellFade());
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
        if (CursorOverPill() || Pill.ContextMenu?.IsOpen == true || _dragOver || _draggingOut || _keyboardOn)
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

    // al cerrarse vuelve a la pestaña de inicio
    void ResetTab() => TabHome.IsChecked = true;

    void EndDodge()
    {
        _dwellTimer.Stop();
        SetClickThrough(false);
        FadePill(1);
    }

    // la pildora o la burbuja (si se ve)
    bool CursorOverPill()
    {
        if (!GetCursorPos(out var p) || PresentationSource.FromVisual(Pill) is null) return false;
        return Over(Pill, p) || (Bubble.Visibility == Visibility.Visible && Bubble.Opacity > 0.5 && Over(Bubble, p));
    }

    static bool Over(FrameworkElement el, POINT p)
    {
        // PointFromScreen ya toma en cuenta el desplazamiento de la burbuja
        var local = el.PointFromScreen(new Point(p.X, p.Y));
        const double slack = 4;
        return local.X >= -slack && local.Y >= -slack
            && local.X <= el.ActualWidth + slack && local.Y <= el.ActualHeight + slack;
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
        _store.Top?.Id == OsdConnector.ActivityId && SettingsService.Current.OsdConnector ? IslandState.Osd
        : _store.Items.Count > 0 || (_media.HasSession && _media.IsPlaying) ? IslandState.Activity
        : IslandState.Idle;

    void SetState(IslandState next, bool force = false)
    {
        if (next == _state && !force) return;
        _state = next;
        MemoryTrim.Touch();

        switch (next)
        {
            case IslandState.Idle:
                Morph(IdleWidth(), IdleSize.Height, IdleSize.Height / 2);
                ShowView(IdleView);
                break;
            case IslandState.Activity:
                Morph(ActivitySize.Width, ActivitySize.Height, ActivitySize.Height / 2);
                ShowView(ActivityView);
                break;
            case IslandState.Osd:
                EndDodge();
                Morph(OsdSize.Width, OsdHeight(), 28);
                ShowView(OsdView);
                break;
            case IslandState.Expanded:
                ShowTabHint();
                SystemMonitor.RefreshTemperature();
                RefreshStats();
                Morph(ExpandedWidth, ExpandedHeight(), 20);
                ShowView(ExpandedView);
                break;
        }

        UpdateBubble();
        ApplyAutoHide();
        RefreshTimeline();

        if (next != IslandState.Osd) HideMixer();

        if (next != IslandState.Expanded)
        {
            MarkHintSeen();
            TabHint.Visibility = Visibility.Collapsed;
            ResetTab();
            DisableKeyboard();
            // termina la visita: regresa a su pantalla
            if (_visitScreen != null)
            {
                _visitScreen = null;
                PositionWindow();
            }
        }
        UpdateViz();
    }

    // la pildora en reposo crece si trae clima, mayusculas o archivos
    double IdleWidth()
    {
        IdleIndicators.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = IdleIndicators.DesiredSize.Width;
        return w <= 0 ? IdleSize.Width : Math.Max(IdleSize.Width, Math.Ceiling(14 + w + 34));
    }

    // se mide el contenido de la pestaña abierta (margenes incluidos) + el borde
    double ExpandedHeight()
    {
        ExpandedView.Measure(new Size(ExpandedWidth - 2, double.PositiveInfinity));
        return Math.Min(Math.Ceiling(ExpandedView.DesiredSize.Height) + 2, MaxExpandedHeight);
    }

    // ultimo tamaño pedido: si es el mismo no se reinicia la animacion
    (double W, double H, double R) _morphTarget;

    void Morph(double width, double height, double radius)
    {
        if (_morphTarget == (width, height, radius)) return;
        _morphTarget = (width, height, radius);
        var duration = Settings.Anim(Settings.MorphMs);

        // crecer de una vez; encoger cuando acabe la animacion
        FitWindow(height, shrink: false);
        _fitTimer.Stop();
        _fitTimer.Interval = duration + TimeSpan.FromMilliseconds(80);
        _fitTimer.Start();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();

        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(width, duration) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(height, duration) { EasingFunction = ease });
        BeginAnimation(PillRadiusProperty, new DoubleAnimation(radius, duration) { EasingFunction = ease });
    }

    void ShowView(FrameworkElement view)
    {
        foreach (var v in new FrameworkElement[] { IdleView, ActivityView, OsdView, ExpandedView })
        {
            var visible = v == view;
            v.IsHitTestVisible = visible && (v == ExpandedView || v == OsdView);
            // al salir se va rapido, al entrar espera un poco a que la pildora crezca
            var anim = new DoubleAnimation(visible ? 1 : 0, Settings.Anim(Settings.FadeMs))
            {
                BeginTime = visible ? Settings.Anim(Settings.MorphMs / 3) : TimeSpan.Zero
            };
            v.BeginAnimation(OpacityProperty, anim);
        }
    }

    // al pasar de largo queda tenue; si te quedas encima se va aclarando hasta abrirse
    internal static AnimationTimeline DwellFade()
    {
        var dwell = SettingsService.DwellMs;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(Settings.DodgeOpacity, KeyTime.FromTimeSpan(Settings.Anim(120))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(Settings.DodgeOpacity, KeyTime.FromTimeSpan(Settings.Anim(dwell * 0.35))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(Settings.Anim(dwell)), new CubicEase { EasingMode = EasingMode.EaseIn }));
        return a;
    }

    // algo urgente llego: la pildora late una vez
    void Pulse()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var a = new DoubleAnimation(1, 1.07, TimeSpan.FromMilliseconds(140))
        {
            AutoReverse = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    void FadePill(double to) =>
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(to, Settings.Anim(150)));

    // ---------- contenido ----------

    void Refresh()
    {
        var top = _store.Top;
        var playing = _media.HasSession && _media.IsPlaying;

        RefreshOsd();

        // vista compacta: manda la actividad mas reciente, si no la musica
        if (top is not null)
        {
            SetArt(ActArt, top.Art);
            ActGlyph.Text = top.GlyphText;
            ActGlyph.Visibility = top.HasArt ? Visibility.Collapsed : Visibility.Visible;
            ActTitle.Text = top.Title;
            ActSubtitle.Text = top.Subtitle ?? "";
            // sin subtitulo el titulo usa ese espacio
            ActSubtitle.Visibility = string.IsNullOrEmpty(top.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
            ActTitle.MaxWidth = string.IsNullOrEmpty(top.Subtitle) ? 250 : 170;
            ActProgress.Visibility = top.HasProgress ? Visibility.Visible : Visibility.Collapsed;
            SetProgress(top.Id, top.ProgressValue);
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
            ActTitle.Text = _media.Title ?? Loc.T("Reproduciendo");
            ActSubtitle.Text = _media.Artist ?? "";
            ActSubtitle.Visibility = string.IsNullOrEmpty(_media.Artist) ? Visibility.Collapsed : Visibility.Visible;
            ActTitle.MaxWidth = string.IsNullOrEmpty(_media.Artist) ? 250 : 170;
            ActProgress.Visibility = Visibility.Collapsed;
            ActPercent.Visibility = Visibility.Collapsed;
            ActState.Text = Glyphs.Volume;
            ActState.Visibility = SettingsService.Current.Visualizer ? Visibility.Collapsed : Visibility.Visible;
        }

        // las demas actividades (sin contar volumen y similares)
        var more = top is null ? 0 : _store.Items.Count(a => a != top && a.Kind != Models.ActivityKinds.Osd);
        if (BubbleActivity() is not null) more--;
        ActMore.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActMoreText.Text = $"+{more}";

        // algo urgente nuevo: un latido para que lo notes
        var urgent = _store.Items.Where(Models.ActivityKinds.IsUrgent).Select(a => a.Id).ToList();
        if (urgent.Any(id => !_seenUrgent.Contains(id)))
        {
            // vistazo: se abre 3 s y se cierra sola (si no estas escribiendo ni esta escondida)
            if (SettingsService.Current.Peek && _state != IslandState.Expanded && IsVisible && !_keyboardOn && !_dragOver)
                Dispatcher.BeginInvoke(new Action(() => Expand(grace: TimeSpan.FromSeconds(3))), DispatcherPriority.Background);
            else Pulse();
        }
        _seenUrgent = urgent.ToHashSet();

        // vista expandida
        MediaCard.Visibility = _media.HasSession ? Visibility.Visible : Visibility.Collapsed;
        if (_media.HasSession)
        {
            MediaTitle.Text = _media.Title ?? Loc.T("Sin título");
            MediaArtist.Text = _media.Artist ?? "";
            SetArt(MediaArt, _media.Art);
            PlayPauseGlyph.Text = _media.IsPlaying ? Glyphs.Pause : Glyphs.Play;
            if (PlayBtn.ToolTip is ToolTip tip) tip.Content = _media.IsPlaying ? "Pausar" : "Reproducir";
        }

        var n = _store.Items.Count(a => a.Kind != Models.ActivityKinds.Osd);
        Divider.Visibility = _media.HasSession && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActivitiesHost.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = !_media.HasSession && n == 0 ? Visibility.Visible : Visibility.Collapsed;

        RefreshExtras();
        if (_state == IslandState.Expanded) Morph(ExpandedWidth, ExpandedHeight(), 20);
        else SetState(ResolveCompactState());
        UpdateViz();
        UpdateBubble();
        RefreshTimeline();
    }

    // misma actividad: la barra avanza suave; otra distinta: brinca directo
    string? _progressId;
    HashSet<string> _seenUrgent = new();

    void SetProgress(string id, double value)
    {
        var ms = id == _progressId ? 250 : 0;
        _progressId = id;
        ActProgress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
            new DoubleAnimation(value, Settings.Anim(ms)) { EasingFunction = new QuadraticEase() });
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

    // iconos del clima en cuadricula de 24, con el mismo trazo que los del menu
    static readonly Dictionary<string, Geometry> WeatherIcons = new()
    {
        ["sol"] = Geometry.Parse("M12 3v2M12 19v2M3 12h2M19 12h2M5.6 5.6l1.4 1.4M17 17l1.4 1.4M5.6 18.4L7 17M17 7l1.4-1.4M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8z"),
        ["luna"] = Geometry.Parse("M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z"),
        ["nube"] = Geometry.Parse("M7 18h10a4 4 0 0 0 .6-7.96A6 6 0 0 0 6.1 9.1A4.5 4.5 0 0 0 7 18z"),
        ["lluvia"] = Geometry.Parse("M7 14h10a4 4 0 0 0 .6-7.96A6 6 0 0 0 6.1 5.1A4.5 4.5 0 0 0 7 14zM8 17l-1 3M12 17l-1 3M16 17l-1 3"),
        ["nieve"] = Geometry.Parse("M7 14h10a4 4 0 0 0 .6-7.96A6 6 0 0 0 6.1 5.1A4.5 4.5 0 0 0 7 14zM8 18v.01M12 18v.01M16 18v.01M10 21v.01M14 21v.01"),
        ["tormenta"] = Geometry.Parse("M7 14h10a4 4 0 0 0 .6-7.96A6 6 0 0 0 6.1 5.1A4.5 4.5 0 0 0 7 14zM13 15l-3 4h4l-3 4"),
    };

    static Geometry? WeatherIcon(string? kind) => kind != null && WeatherIcons.TryGetValue(kind, out var g) ? g : null;

    // la primera vez: como se abre, porque no es obvio
    void ShowWelcome()
    {
        if (SettingsService.Current.WelcomeShown) return;
        SettingsService.Update(s => s.WelcomeShown = true);
        _store.UpsertLocal(new Models.ActivityRequest
        {
            Id = "delos-bienvenida",
            Title = "Hola, soy Delos",
            Subtitle = "Deja el cursor quieto encima para abrirme",
            Glyph = "E8BD",
            Source = "delos",
            Kind = Models.ActivityKinds.Info,
            Actions = new()
            {
                new() { Id = "ok", Label = "Entendido" },
                new() { Id = "settings", Label = "Ver Ajustes" },
            },
            Ttl = 0,
        }, action =>
        {
            if (action == "settings") SettingsWindow.Open(_updates);
        });
    }

    // ---------- extras: clima, mayusculas, bandeja, portapapeles ----------

    void RefreshExtras()
    {
        // clima
        var hasWeather = WeatherConnector.Temp is not null;
        var temp = hasWeather ? $"{WeatherConnector.Temp:0}°" : "";
        IdleWeather.Visibility = HeaderWeather.Visibility = hasWeather ? Visibility.Visible : Visibility.Collapsed;
        IdleWeatherIcon.Data = HeaderWeatherIcon.Data = WeatherIcon(WeatherConnector.Symbol);
        IdleWeatherTemp.Text = HeaderWeatherTemp.Text = temp;
        HeaderWeather.ToolTip = WeatherConnector.Place;

        // mayusculas
        var caps = CapsLockConnector.IsOn ? Visibility.Visible : Visibility.Collapsed;
        IdleCaps.Visibility = caps;
        ActCaps.Visibility = caps;

        // micro silenciado
        var muted = MicConnector.IsMuted ? Visibility.Visible : Visibility.Collapsed;
        IdleMic.Visibility = muted;
        ActMic.Visibility = muted;
        MicMenu.Header = Loc.T(MicConnector.IsMuted ? "Activar micrófono" : "Silenciar micrófono");
        MicMenu.IsEnabled = SettingsService.Current.MicConnector;
        UpdateViz();

        // bandeja
        var files = ShelfService.Items.Count;
        IdleShelf.Visibility = files > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleShelfCount.Text = files.ToString();
        ShelfCount.Text = files.ToString();
        ShelfCount.Visibility = files > 0 ? Visibility.Visible : Visibility.Collapsed;
        DropZone.Visibility = files == 0 || _dragOver ? Visibility.Visible : Visibility.Collapsed;
        DropTitle.Text = Loc.T(_dragOver ? "Suelta para agregarlos" : "Suelta aquí tus archivos");
        DropBorder.SetResourceReference(Shape.StrokeProperty, _dragOver ? "Accent" : "SecondaryBorder");
        ShelfHost.Visibility = ShelfFooter.Visibility = files > 0 ? Visibility.Visible : Visibility.Collapsed;
        DragAllText.Text = Loc.T(files == 1 ? "Arrastrar" : $"Arrastrar los {files}");

        // avisos que se fueron
        var unseen = HistoryService.Unseen;
        var history = HistoryService.Items.Count;
        IdleHistory.Visibility = unseen > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleHistoryCount.Text = unseen.ToString();
        HistoryBadge.Visibility = unseen > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryCount.Text = unseen > 9 ? "9+" : unseen.ToString();
        HistoryHost.Visibility = HistoryFooter.Visibility = history > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryEmpty.Visibility = history == 0 ? Visibility.Visible : Visibility.Collapsed;

        // colores recientes
        ColorsRow.Visibility = ColorHistory.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // portapapeles
        var clips = ClipboardHistoryConnector.Items.Count;
        ClipCount.Text = clips.ToString();
        ClipCount.Visibility = clips > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipHost.Visibility = ClipFooter.Visibility = clips > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipEmpty.Visibility = clips == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipEmpty.Text = SettingsService.Current.ClipboardConnector
            ? "Todavía no copias nada\nLo que copies aparece aquí"
            : "El historial está apagado\nPréndelo en Ajustes → Conectores";

        if (_state == IslandState.Idle) Morph(IdleWidth(), IdleSize.Height, IdleSize.Height / 2);
        else if (_state == IslandState.Expanded) Morph(ExpandedWidth, ExpandedHeight(), 20);
    }

    // solo se pinta mientras esta abierta
    void RefreshStats()
    {
        if (_state != IslandState.Expanded) return;
        var t = SystemMonitor.Temperature is { } c ? $" · {c:0}°" : "";
        StatsText.Text = Loc.T($"CPU {SystemMonitor.Cpu:0}% · RAM {SystemMonitor.Ram:0}%{t}");
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        // el evento puede llegar antes de que exista el contenido
        if (HomePanel is null || ShelfPanel is null || ClipPanel is null || HistoryPanel is null) return;
        HistoryPanel.Visibility = TabHistory.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ShowTabHint();
        // al verlos ya no cuentan como nuevos (un momento despues, para que alcances a ver los puntos)
        if (TabHistory.IsChecked == true) DelayMarkSeen();
        HomePanel.Visibility = TabHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.Visibility = TabShelf.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ClipPanel.Visibility = TabClip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (_state == IslandState.Expanded) Morph(ExpandedWidth, ExpandedHeight(), 20);
    }

    // ---------- barritas de la musica ----------

    // musica: lo que suena; juntas: tu voz cuando una app usa el micro
    bool _vizMic;

    void UpdateViz()
    {
        var top = _store.Top;
        var mic = _state == IslandState.Activity && top?.Id == "privacy-mic" && SettingsService.Current.MicConnector;
        var music = _state == IslandState.Activity && top is null
                    && _media.HasSession && _media.IsPlaying && SettingsService.Current.Visualizer;
        _vizMic = mic;
        var show = mic || music;
        VizBars.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        foreach (Rectangle r in VizBars.Children)
            r.SetResourceReference(Shape.FillProperty, mic && MicConnector.IsMuted ? "Danger" : "Accent");
        if (show && !_vizTimer.IsEnabled) _vizTimer.Start();
        else if (!show && _vizTimer.IsEnabled) _vizTimer.Stop();
    }

    // un solo nivel (el pico) repartido en 4 barras con algo de movimiento propio
    void VizTick(object? sender, EventArgs e)
    {
        var raw = _vizMic ? (MicConnector.IsMuted ? 0 : MicConnector.Peak() * 2.2) : _meter.Peak() * 1.6;
        var peak = Math.Min(1, raw);
        var t = Environment.TickCount64 / 1000.0;
        for (var i = 0; i < _bars.Length; i++)
        {
            var wave = 0.55 + 0.45 * Math.Sin(t * (5 + i * 1.7) + i * 1.3);
            var target = peak < 0.02 ? 0 : peak * (0.5 + 0.5 * wave) * (0.8 + 0.2 * _rng.NextDouble());
            // sube rapido y baja suave
            _bars[i] += (target - _bars[i]) * (target > _bars[i] ? 0.6 : 0.25);
            // si casi no cambio no se redibuja
            var bar = (Rectangle)VizBars.Children[i];
            var h = Math.Round(3 + _bars[i] * 13);
            if (Math.Abs(bar.Height - h) >= 1) bar.Height = h;
        }
    }

    // ---------- clic en una actividad: abre su app ----------

    void ActivityRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Models.LiveActivity { HasOpen: true } a }) return;
        OpenTarget(a.Open!);
        SetState(ResolveCompactState());
    }

    void MediaOpen_Click(object sender, MouseButtonEventArgs e)
    {
        _media.OpenPlayer();
        SetState(ResolveCompactState());
    }

    // archivo: la carpeta con el seleccionado; lo demas (carpeta, URL, ms-settings:, taskmgr) se abre tal cual
    static void OpenTarget(string target)
    {
        try
        {
            if (System.IO.File.Exists(target))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch { }
    }

    // ---------- burbuja: la segunda actividad aparte ----------

    // musica si suena; si no, la siguiente actividad
    Models.LiveActivity? BubbleActivity()
    {
        var top = _store.Top;
        if (_state != IslandState.Activity || top is null || !SettingsService.Current.Bubble) return null;
        if (_media.HasSession && _media.IsPlaying) return null;
        return _store.Items.FirstOrDefault(a => a != top && a.Kind != Models.ActivityKinds.Osd);
    }

    bool BubbleHasMusic() =>
        _state == IslandState.Activity && _store.Top is not null && SettingsService.Current.Bubble
        && _media.HasSession && _media.IsPlaying;

    void UpdateBubble()
    {
        var second = BubbleActivity();
        var music = BubbleHasMusic();
        var show = second is not null || music;

        if (show)
        {
            if (music)
            {
                BubbleGlyph.Text = Glyphs.Music;
                BubbleGlyph.SetResourceReference(TextBlock.ForegroundProperty, "IconBrush");
                SetBubbleArt(_media.Art);
                BubbleRing.Visibility = Visibility.Collapsed;
            }
            else
            {
                BubbleGlyph.Text = second!.GlyphText;
                BubbleGlyph.SetResourceReference(TextBlock.ForegroundProperty, second.IsDanger ? "Danger" : "IconBrush");
                SetBubbleArt(second.Art);
                // anillo: la raya mide lo que lleva de avance (en unidades del grosor)
                BubbleRing.Visibility = second.HasProgress ? Visibility.Visible : Visibility.Collapsed;
                var length = Math.PI * (BubbleRing.Width - BubbleRing.StrokeThickness) / BubbleRing.StrokeThickness;
                BubbleRing.StrokeDashArray = new DoubleCollection { Math.Max(0.01, second.ProgressValue) * length, length };
            }
        }

        var visible = Bubble.Visibility == Visibility.Visible && Bubble.Opacity > 0.5;
        if (show == visible) return;

        var d = Settings.Anim(Settings.MorphMs);
        if (show)
        {
            Bubble.Visibility = Visibility.Visible;
            Bubble.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d) { BeginTime = Settings.Anim(Settings.MorphMs / 2) });
            var pop = new DoubleAnimation(0.6, 1, d) { BeginTime = Settings.Anim(Settings.MorphMs / 2), EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
            BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
        else
        {
            var fade = new DoubleAnimation(0, Settings.Anim(Settings.FadeMs));
            fade.Completed += (_, _) => { if (Bubble.Opacity < 0.01) Bubble.Visibility = Visibility.Collapsed; };
            Bubble.BeginAnimation(OpacityProperty, fade);
            var shrink = new DoubleAnimation(0.6, Settings.Anim(Settings.FadeMs));
            BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        }
    }

    void SetBubbleArt(ImageSource? art)
    {
        BubbleArt.Fill = art is null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        BubbleArt.Visibility = art is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // la burbuja sigue el borde derecho de la pildora mientras cambia de tamaño
    void Pill_SizeChanged(object sender, SizeChangedEventArgs e) =>
        BubbleShift.X = Pill.ActualWidth / 2 + 8 + Bubble.Width / 2;

    // ---------- modo oculto ----------

    void ApplyAutoHide()
    {
        var want = SettingsService.Current.AutoHide && _state == IslandState.Idle && !_dragOver && IsVisible;
        if (!want)
        {
            _edgeTimer.Stop();
            Untuck();
            return;
        }
        _lastNear = DateTime.UtcNow;
        _edgeTimer.Start();
    }

    // escondida: espera el cursor en el borde de arriba; visible sin nada: se esconde a los 1.5 s
    void EdgeTick(object? sender, EventArgs e)
    {
        if (!SettingsService.Current.AutoHide || _state != IslandState.Idle)
        {
            ApplyAutoHide();
            return;
        }

        var atEdge = CursorAtTopEdge();
        if (_tucked)
        {
            if (atEdge)
            {
                Untuck();
                _lastNear = DateTime.UtcNow;
            }
            return;
        }

        if (atEdge || CursorOverPill() || _dwellTimer.IsEnabled || Pill.ContextMenu?.IsOpen == true) _lastNear = DateTime.UtcNow;
        else if ((DateTime.UtcNow - _lastNear).TotalMilliseconds > 1500) Tuck();
    }

    // pegado arriba y cerca del centro de la pantalla de la isla
    bool CursorAtTopEdge()
    {
        if (!GetCursorPos(out var p)) return false;
        var b = TargetScreen().Bounds;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var center = b.Left + b.Width / 2;
        return p.Y <= b.Top + 2 && Math.Abs(p.X - center) <= 220 * dpi;
    }

    void Tuck()
    {
        if (_tucked) return;
        _tucked = true;
        _dwellTimer.Stop();
        SetClickThrough(true);
        var d = Settings.Anim(Settings.MorphMs);
        PillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-(IdleSize.Height + 14), d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
    }

    void Untuck()
    {
        if (!_tucked) return;
        _tucked = false;
        SetClickThrough(false);
        var d = Settings.Anim(Settings.MorphMs);
        PillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
    }

    // ---------- tamaño ----------

    double _scale;

    // chica / normal / grande: se escala todo junto (la ventana crece igual)
    void ApplyScale()
    {
        var s = SettingsService.IslandScale;
        if (Math.Abs(s - _scale) < 0.001) return;
        _scale = s;
        Root.LayoutTransform = s == 1 ? Transform.Identity : new ScaleTransform(s, s);
        Width = 520 * s;
        _winH = 0;
        FitWindow(Math.Max(_morphTarget.H, Pill.Height), shrink: true);
        PositionWindow();
        UpdateArtPixels();
    }

    // la ventana solo mide de alto lo que ocupa la pildora: lo transparente tambien se dibuja
    double _winH;

    void FitWindow(double pillHeight, bool shrink)
    {
        if (double.IsNaN(pillHeight) || pillHeight <= 0) pillHeight = 34;
        // margen de arriba + el latido (7 %) + la sombra; la burbuja mide 40
        var h = Math.Ceiling(6 + Math.Max(pillHeight, 40) * 1.08 + 30);
        if (!shrink) h = Math.Max(h, _winH);
        if (Math.Abs(h - _winH) < 1) return;
        _winH = h;
        Height = h * _scale;
    }

    // portada mas grande: 56 de la tarjeta de musica
    void UpdateArtPixels() =>
        MediaService.ArtPixels = (int)Math.Ceiling(56 * _scale * VisualTreeHelper.GetDpi(this).DpiScaleX);

    // ---------- barra de la cancion ----------

    void RefreshTimeline()
    {
        var show = _media.HasSession && _media.HasTimeline;
        if ((TimelineRow.Visibility == Visibility.Visible) != show)
        {
            TimelineRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (_state == IslandState.Expanded) Morph(ExpandedWidth, ExpandedHeight(), 20);
        }

        var run = show && _state == IslandState.Expanded && _media.IsPlaying;
        if (run && !_timelineTimer.IsEnabled) _timelineTimer.Start();
        else if (!run && _timelineTimer.IsEnabled) _timelineTimer.Stop();
        if (!show) return;

        TimeSlider.IsEnabled = _media.CanSeek;
        TimeSlider.Maximum = _media.Duration.TotalSeconds;
        TimeTotal.Text = Clock(_media.Duration);
        // mientras arrastras manda tu dedo
        if (TimeSlider.IsMouseCaptureWithin) return;
        _syncingTime = true;
        TimeSlider.Value = _media.Position.TotalSeconds;
        _syncingTime = false;
        TimeElapsed.Text = Clock(_media.Position);
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    void TimeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingTime || TimeElapsed is null) return;
        TimeElapsed.Text = Clock(TimeSpan.FromSeconds(e.NewValue));
    }

    // al soltar (o con un clic) se brinca a ese punto
    void TimeSlider_MouseUp(object sender, MouseButtonEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(() => _ = _media.SeekAsync(TimeSpan.FromSeconds(TimeSlider.Value))), DispatcherPriority.Background);

    // ---------- volumen y brillo con el mouse ----------

    void RefreshOsd()
    {
        if (_store.Top?.Id != OsdConnector.ActivityId) return;
        var bright = OsdConnector.IsBrightness;
        // la salida de audio solo tiene sentido con el volumen
        OsdOutputBtn.Visibility = bright ? Visibility.Collapsed : Visibility.Visible;
        var level = bright ? OsdConnector.Level : (OsdConnector.Muted ? 0 : OsdConnector.Level);

        OsdTitle.Text = Loc.T(bright ? "Brillo" : OsdConnector.Muted ? "Volumen · silenciado" : "Volumen");
        OsdIcon.Content = (bright ? "\uE706" : OsdConnector.Muted || level < 0.01 ? "\uE74F" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995");
        OsdIcon.ToolTip = Loc.Tn(bright ? null : OsdConnector.Muted ? "Quitar silencio" : "Silenciar");
        OsdPercent.Text = $"{level * 100:0}%";

        // mientras arrastras no se pelea con lo que dice Windows
        if (OsdSlider.IsMouseCaptureWithin) return;
        _syncingOsd = true;
        OsdSlider.Value = level * 100;
        _syncingOsd = false;
    }

    void OsdSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingOsd || OsdView is null) return;
        var level = e.NewValue / 100;
        OsdPercent.Text = $"{e.NewValue:0}%";
        if (OsdConnector.IsBrightness) OsdConnector.SetBrightness(level);
        else OsdConnector.SetVolume(level);
        OsdConnector.KeepAlive();
    }

    // la rueda sube o baja de 2 en 2
    void Osd_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_state != IslandState.Osd) return;
        OsdSlider.Value = Math.Clamp(OsdSlider.Value + (e.Delta > 0 ? 2 : -2), 0, 100);
        e.Handled = true;
    }

    // ---------- volumen por app ----------

    AudioMixer? _mixer;
    ContextMenu? _audioMenu;

    double OsdHeight() => OsdApps.Visibility == Visibility.Visible
        ? OsdSize.Height + OsdApps.Children.Count * 34 + 12
        : OsdSize.Height;

    void ShowMixer()
    {
        if (_mixer != null || OsdConnector.IsBrightness) return;
        _mixer = AudioMixer.Open();
        OsdApps.Children.Clear();
        foreach (var app in _mixer.Apps) OsdApps.Children.Add(MixerRow(app));
        OsdApps.Visibility = OsdApps.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Morph(OsdSize.Width, OsdHeight(), 28);
    }

    void HideMixer()
    {
        if (_mixer == null) return;
        OsdApps.Visibility = Visibility.Collapsed;
        OsdApps.Children.Clear();
        _mixer.Dispose();
        _mixer = null;
    }

    // icono (clic silencia) · nombre · barra · porcentaje
    FrameworkElement MixerRow(AudioMixer.App app)
    {
        var g = new Grid { Height = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

        var icon = new Button { Style = (Style)FindResource("IconButton"), Width = 26, Height = 26, ToolTip = CenteredTip(Loc.T("Silenciar")) };
        var img = new Image { Source = app.Icon, Width = 16, Height = 16 };
        icon.Content = app.Icon is null ? new TextBlock { Text = "\uE767", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12 } : img;
        icon.Opacity = app.Muted ? 0.4 : 1;
        g.Children.Add(icon);

        var name = new TextBlock { Text = app.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0, 8, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        Grid.SetColumn(name, 1);
        g.Children.Add(name);

        var slider = new Slider { Style = (Style)FindResource("IslandSlider"), VerticalAlignment = VerticalAlignment.Center, Value = app.Volume * 100 };
        Grid.SetColumn(slider, 2);
        g.Children.Add(slider);

        var pct = new TextBlock { Text = $"{app.Volume * 100:0}%", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        pct.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        Grid.SetColumn(pct, 3);
        g.Children.Add(pct);

        slider.ValueChanged += (_, e) =>
        {
            AudioMixer.SetVolume(app, (float)(e.NewValue / 100));
            pct.Text = $"{e.NewValue:0}%";
            icon.Opacity = 1;
            OsdConnector.KeepAlive();
        };
        // la rueda encima de una app mueve solo esa
        g.PreviewMouseWheel += (_, e) =>
        {
            slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? 2 : -2), 0, 100);
            e.Handled = true;
        };
        icon.Click += (_, _) =>
        {
            AudioMixer.ToggleMute(app);
            icon.Opacity = app.Muted ? 0.4 : 1;
            OsdConnector.KeepAlive();
        };
        return g;
    }

    // el icono silencia (solo volumen)
    void OsdIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!OsdConnector.IsBrightness) OsdConnector.ToggleMute();
        OsdConnector.KeepAlive();
    }

    void OsdHoverTick(object? sender, EventArgs e)
    {
        if (_state != IslandState.Osd)
        {
            _osdHover.Stop();
            return;
        }
        // tambien mientras eliges la salida de audio
        if (CursorOverPill() || OsdSlider.IsMouseCaptureWithin || _audioMenu?.IsOpen == true) OsdConnector.KeepAlive();
        else _osdHover.Stop();
    }

    // ---------- calculadora ----------

    // la isla normalmente no toma el foco; para escribir si hace falta
    void CalcBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        EnableKeyboard();
        CalcBox.Focus();
        // clic en el borde o el icono: el cursor al final
        if (!IsInside(e.OriginalSource as DependencyObject, CalcBox))
        {
            CalcBox.CaretIndex = CalcBox.Text.Length;
            e.Handled = true;
        }
    }

    void EnableKeyboard()
    {
        if (_keyboardOn || _hwnd == IntPtr.Zero) return;
        _keyboardOn = true;
        var fg = GetForegroundWindow();
        if (fg != _hwnd) _prevForeground = fg;
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE);
        Activate();
    }

    // regresa el foco a la app donde estabas
    void DisableKeyboard()
    {
        if (!_keyboardOn || _hwnd == IntPtr.Zero) return;
        _keyboardOn = false;
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE);
        Keyboard.ClearFocus();
        if (IsActive && _prevForeground != IntPtr.Zero) SetForegroundWindow(_prevForeground);
        _lastOverPill = DateTime.UtcNow;
    }

    void CalcBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        CalcHint.Visibility = CalcBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var r = QuickCalc.Evaluate(CalcBox.Text);
        CalcResult.Text = r is null ? "" : "= " + r;
    }

    void CalcBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CalcBox.Clear();
            e.Handled = true;
            SetState(ResolveCompactState());
        }
        else if (e.Key == Key.Enter && QuickCalc.Evaluate(CalcBox.Text) is { } r)
        {
            // Enter copia el resultado (sin unidades si es un numero)
            var value = r.Split(' ')[0];
            var text = double.TryParse(value.Replace(",", ""), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _) && !r.Contains(' ') ? value.Replace(",", "") : r;
            try { Clipboard.SetText(text); } catch { }
            CalcResult.Text = Loc.T("Copiado ✓");
            e.Handled = true;
            // al segundo y medio vuelve a mostrar el resultado
            var shown = CalcBox.Text;
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(1500);
                if (CalcBox.Text == shown) CalcBox_TextChanged(CalcBox, null!);
            });
        }
    }

    // ---------- salida de audio ----------

    void AudioBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = sender as UIElement ?? AudioBtn, Placement = PlacementMode.Bottom };
        _audioMenu = menu;
        var outputs = AudioOutputs.List();
        if (outputs.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("Sin salidas de audio"), IsEnabled = false });
        foreach (var o in outputs)
        {
            var item = new MenuItem { Header = o.Name, IsChecked = o.IsDefault };
            item.Click += (_, _) =>
            {
                if (!AudioOutputs.SetDefault(o.Id)) return;
                _store.UpsertLocal(new Models.ActivityRequest
                {
                    Id = "delos-salida",
                    Title = "Sonido en",
                    Subtitle = o.Name,
                    Glyph = "E7F5",
                    Source = "delos.audio",
                    Kind = Models.ActivityKinds.Osd,
                    Ttl = 3,
                }, null);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // el menu solo se cierra al hacer clic afuera si la isla esta al frente;
    // como la isla no toma el foco, se activa justo antes de abrirlo (despues el menu parpadea)
    void Pill_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        EndDodge();
        EnableKeyboard();
    }

    // al cerrarse regresa el foco a tu app
    void IslandMenu_Closed(object sender, RoutedEventArgs e) => DisableKeyboard();

    void MicMenu_Click(object sender, RoutedEventArgs e) => MicConnector.Toggle();
    void ColorMenu_Click(object sender, RoutedEventArgs e) => _picker.Start();
    void PasswordMenu_Click(object sender, RoutedEventArgs e) => _passwords.Generate();

    // ---------- bandeja: soltar archivos en la isla ----------

    void Pill_DragEnter(object sender, DragEventArgs e)
    {
        if (!AcceptsDrop(e)) return;
        if (_dragOver) return;
        _dragOver = true;
        EndDodge();
        TabShelf.IsChecked = true;
        if (_state != IslandState.Expanded) Expand(grace: TimeSpan.FromSeconds(2));
        RefreshExtras();
    }

    void Pill_DragOver(object sender, DragEventArgs e)
    {
        if (!AcceptsDrop(e)) return;
        _lastOverPill = DateTime.UtcNow;
    }

    // tambien llega al pasar entre elementos de adentro; solo cuenta si de verdad salio
    void Pill_DragLeave(object sender, DragEventArgs e)
    {
        if (!_dragOver || CursorOverPill()) return;
        _dragOver = false;
        _lastOverPill = DateTime.UtcNow;
        RefreshExtras();
    }

    void Pill_Drop(object sender, DragEventArgs e)
    {
        var wasOver = _dragOver;
        _dragOver = false;
        if (AcceptsDrop(e) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            ShelfService.Add(paths);
        // se queda abierta un momento para que veas lo que soltaste
        _lastOverPill = DateTime.UtcNow + TimeSpan.FromSeconds(1.5);
        if (wasOver) RefreshExtras();
    }

    bool AcceptsDrop(DragEventArgs e)
    {
        var ok = !_draggingOut && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        return ok;
    }

    // ---------- bandeja: sacar archivos de la isla ----------

    void ShelfTile_Down(object sender, MouseButtonEventArgs e)
    {
        // la x de quitar no inicia arrastre
        _pressedTile = IsInsideButton(e.OriginalSource as DependencyObject) ? null : (sender as FrameworkElement)?.DataContext as ShelfItem;
        _dragStart = e.GetPosition(this);
    }

    void ShelfTile_Move(object sender, MouseEventArgs e)
    {
        if (_pressedTile is not { } item || e.LeftButton != MouseButtonState.Pressed || !MovedEnough(e)) return;
        _pressedTile = null;
        DragOut((DependencyObject)sender, new[] { item.Path });
    }

    // clic sin arrastrar: abre el archivo
    void ShelfTile_Up(object sender, MouseButtonEventArgs e)
    {
        if (_pressedTile is not { } item) return;
        _pressedTile = null;
        try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); } catch { }
    }

    void DragAll_Down(object sender, MouseButtonEventArgs e)
    {
        _pressedAll = true;
        _dragStart = e.GetPosition(this);
    }

    void DragAll_Move(object sender, MouseEventArgs e)
    {
        if (!_pressedAll || e.LeftButton != MouseButtonState.Pressed || !MovedEnough(e)) return;
        _pressedAll = false;
        DragOut((DependencyObject)sender, ShelfService.Items.Select(i => i.Path).ToArray());
    }

    bool MovedEnough(MouseEventArgs e)
    {
        var d = e.GetPosition(this) - _dragStart;
        return Math.Abs(d.X) >= SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(d.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    // se arrastra como si vinieran del Explorador: sirve para carpetas, correos y chats
    void DragOut(DependencyObject source, string[] paths)
    {
        if (paths.Length == 0) return;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch { }
        finally
        {
            _draggingOut = false;
            _lastOverPill = DateTime.UtcNow;
            // si los moviste a otra carpeta ya no estan donde estaban
            ShelfService.Prune();
        }
    }

    static bool IsInside(DependencyObject? d, DependencyObject target)
    {
        while (d != null)
        {
            if (ReferenceEquals(d, target)) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    static bool IsInsideButton(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is Button) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    void ShelfRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ShelfItem item }) ShelfService.Remove(item);
    }

    void ShelfClear_Click(object sender, RoutedEventArgs e) => ShelfService.Clear();

    // ---------- portapapeles ----------

    void ClipRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ClipItem item }) return;
        // se cierra primero para que el pegado caiga en tu app
        var hadKeyboard = _keyboardOn;
        SetState(ResolveCompactState());
        if (!hadKeyboard) ClipboardHistoryConnector.Use(item, paste: true);
        // si la isla tenia el foco hay que esperar a que tu app lo recupere
        else Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(120);
            ClipboardHistoryConnector.Use(item, paste: true);
        });
    }

    void ClipCopy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ClipItem item }) ClipboardHistoryConnector.Use(item, paste: false);
        e.Handled = true;
    }

    void ClipClear_Click(object sender, RoutedEventArgs e) => ClipboardHistoryConnector.Clear();

    // un color reciente: se copia en tu formato y salen los demas formatos
    void ColorSwatch_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ColorEntry c }) _picker.ShowPicked(c.Color);
        e.Handled = true;
    }

    void PickColor_Click(object sender, RoutedEventArgs e)
    {
        SetState(ResolveCompactState());
        _picker.Start();
    }

    // ---------- pistas ----------

    static readonly Dictionary<string, string> Hints = new()
    {
        ["inicio"] = "Escribe una cuenta arriba · clic en una actividad abre su app",
        ["bandeja"] = "Arrastra archivos a la isla y luego llévalos a otra carpeta, un correo o un chat",
        ["portapapeles"] = "Tu historial de copiado: clic pega en tu app · el alfiler lo deja fijo",
        ["avisos"] = "Aquí quedan los avisos que ya se fueron, por si no estabas viendo",
    };

    // la que se esta enseñando; se da por vista al cambiar de pestaña o cerrar la isla
    string? _hintShown;

    string CurrentTabKey() =>
        TabShelf.IsChecked == true ? "bandeja" : TabClip.IsChecked == true ? "portapapeles" : TabHistory.IsChecked == true ? "avisos" : "inicio";

    void ShowTabHint()
    {
        MarkHintSeen();
        var key = CurrentTabKey();
        var seen = SettingsService.Current.HintsSeen?.Contains(key) == true;
        TabHint.Visibility = seen || _state != IslandState.Expanded ? Visibility.Collapsed : Visibility.Visible;
        if (seen || _state != IslandState.Expanded) return;
        TabHintText.Text = Loc.T(Hints[key]);
        _hintShown = key;
    }

    void MarkHintSeen()
    {
        if (_hintShown is not { } key) return;
        _hintShown = null;
        SettingsService.Update(s =>
        {
            s.HintsSeen ??= new List<string>();
            if (!s.HintsSeen.Contains(key)) s.HintsSeen.Add(key);
        });
    }

    // ---------- avisos que se fueron ----------

    async void DelayMarkSeen()
    {
        await Task.Delay(1500);
        if (_state == IslandState.Expanded && TabHistory.IsChecked == true) HistoryService.MarkSeen();
    }

    void HistoryRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HistoryItem { HasOpen: true } h }) return;
        OpenTarget(h.Open!);
        SetState(ResolveCompactState());
    }

    void HistoryClear_Click(object sender, RoutedEventArgs e) => HistoryService.Clear();

    void ClipPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ClipItem item }) ClipboardHistoryConnector.TogglePin(item);
        e.Handled = true;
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
        ApplyUpdateMenu.Header = Loc.T($"Actualizar a v{_updates.PendingVersion}");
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
