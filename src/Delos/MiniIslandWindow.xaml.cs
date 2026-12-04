using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Delos.Connectors;
using Delos.Models;
using Delos.Services;
using static Delos.Interop.NativeMethods;

namespace Delos;

// isla chiquita para las pantallas donde no esta la principal
public partial class MiniIslandWindow : Window
{
    static readonly Size IdleSize = new(64, 24);
    static readonly Size AlertSize = new(380, 40);
    const int AlertSeconds = 6;

    readonly DispatcherTimer _dwellTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer _alertTimer = new() { Interval = TimeSpan.FromSeconds(AlertSeconds) };
    IntPtr _hwnd;
    bool _clickThrough;
    bool _alerting;
    bool _showIdle = true;
    DateTime _dwellStart;

    public string DeviceName { get; private set; }

    // pide abrir la isla completa en esta pantalla
    public event Action<string>? OpenRequested;

    public MiniIslandWindow(string deviceName)
    {
        DeviceName = deviceName;
        InitializeComponent();

        _dwellTimer.Tick += DwellTick;
        _alertTimer.Tick += (_, _) => EndAlert();

        CapsLockConnector.Changed += RefreshBadges;
        MicConnector.Changed += RefreshBadges;
        ThemeService.Changed += OnThemeChanged;
        OnThemeChanged(ThemeService.Current);
        RefreshBadges();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            PositionWindow();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(PositionWindow));
        Closed += (_, _) =>
        {
            CapsLockConnector.Changed -= RefreshBadges;
            MicConnector.Changed -= RefreshBadges;
            ThemeService.Changed -= OnThemeChanged;
            _dwellTimer.Stop();
            _alertTimer.Stop();
        };
    }

    System.Windows.Forms.Screen? Screen() =>
        System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == DeviceName);

    // arriba al centro, en pixeles fisicos
    public void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero || Screen() is not { } scr) return;
        var b = scr.Bounds;
        var widthPx = (int)Math.Round(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        SetWindowPos(_hwnd, IntPtr.Zero, b.Left + (b.Width - widthPx) / 2, b.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // sin mini isla (solo avisos) la pildora no se ve hasta que llega algo
    public bool ShowIdle
    {
        get => _showIdle;
        set
        {
            _showIdle = value;
            if (!_alerting) Pill.Visibility = value ? Visibility.Visible : Visibility.Hidden;
        }
    }

    public IntPtr Handle => _hwnd;

    void RefreshBadges()
    {
        MicBadge.Visibility = MicConnector.IsMuted ? Visibility.Visible : Visibility.Collapsed;
        CapsBadge.Visibility = CapsLockConnector.IsOn ? Visibility.Visible : Visibility.Collapsed;
        if (!_alerting) Morph(IdleWidth(), IdleSize.Height);
    }

    double IdleWidth()
    {
        IdleView.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(IdleSize.Width, Math.Ceiling(IdleView.DesiredSize.Width + 28));
    }

    // ---------- aviso urgente ----------

    public void Alert(LiveActivity a)
    {
        _alerting = true;
        Pill.Visibility = Visibility.Visible;
        AlertGlyph.Text = a.GlyphText;
        AlertTitle.Text = a.Title;
        AlertSubtitle.Text = a.Subtitle ?? "";
        AlertChip.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, a.IsDanger ? "DangerChip" : "IslandChip");
        AlertGlyph.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, a.IsDanger ? "Danger" : "IconBrush");
        AlertSubtitle.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, a.IsDanger ? "Danger" : "TextSecondary");

        Morph(AlertSize.Width, AlertSize.Height);
        Fade(IdleView, 0);
        Fade(AlertView, 1, Settings.MorphMs / 3);
        _alertTimer.Stop();
        _alertTimer.Start();
    }

    void EndAlert()
    {
        _alertTimer.Stop();
        if (!_alerting) return;
        _alerting = false;
        Morph(IdleWidth(), IdleSize.Height);
        Fade(AlertView, 0);
        Fade(IdleView, 1, Settings.MorphMs / 3);
        if (!_showIdle) Pill.Visibility = Visibility.Hidden;
    }

    // ---------- abrir: igual que la principal, se esquiva y luego se abre ----------

    void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_dwellTimer.IsEnabled) return;
        _dwellStart = DateTime.UtcNow;
        SetClickThrough(true);
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(Settings.DodgeOpacity, TimeSpan.FromMilliseconds(150)));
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
            Open();
        }
    }

    // un aviso se puede abrir con clic
    void Pill_Click(object sender, MouseButtonEventArgs e) => Open();

    void Open()
    {
        EndAlert();
        OpenRequested?.Invoke(DeviceName);
    }

    void EndDodge()
    {
        _dwellTimer.Stop();
        SetClickThrough(false);
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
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

    // ---------- animaciones ----------

    void Morph(double width, double height)
    {
        var d = TimeSpan.FromMilliseconds(Settings.MorphMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(width, d) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(height, d) { EasingFunction = ease });
        Pill.CornerRadius = new CornerRadius(height / 2);
    }

    static void Fade(UIElement el, double to, int delayMs = 0) =>
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(Settings.FadeMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs)
        });

    void OnThemeChanged(IslandTheme theme) =>
        Pill.Effect = theme.Shadow
            ? new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.12, Color = Color.FromRgb(0x2D, 0x4F, 0x1E) }
            : null;
}
