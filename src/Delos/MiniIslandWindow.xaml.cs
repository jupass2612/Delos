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
    // barritas: solo corren mientras suena algo y se ve esta mini isla
    readonly DispatcherTimer _vizTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
    readonly double[] _bars = new double[3];
    Func<float>? _peak;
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
        _vizTimer.Tick += VizTick;
        IsVisibleChanged += (_, _) => UpdateViz();

        CapsLockConnector.Changed += RefreshBadges;
        MicConnector.Changed += RefreshBadges;
        ApplyScale();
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
            _vizTimer.Stop();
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

    // mismo tamaño que la principal
    public void ApplyScale()
    {
        var s = SettingsService.IslandScale;
        Root.LayoutTransform = s == 1 ? Transform.Identity : new ScaleTransform(s, s);
        Width = 460 * s;
        Height = 64 * s;
        PositionWindow();
    }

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

    // ---------- lo que pasa en la isla principal (version mini) ----------

    bool _playing;

    // top: la actividad principal (null si no hay); art: portada si suena musica
    public void ShowMinimal(LiveActivity? top, ImageSource? art, bool playing, Func<float> peak)
    {
        _peak = peak;
        MiniActivity.Visibility = top is null ? Visibility.Collapsed : Visibility.Visible;
        if (top is not null)
        {
            MiniGlyph.Text = top.GlyphText;
            MiniGlyph.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, top.IsDanger ? "Danger" : "IconBrush");
            MiniRing.Visibility = top.HasProgress ? Visibility.Visible : Visibility.Collapsed;
            var length = Math.PI * (18 - MiniRing.StrokeThickness) / MiniRing.StrokeThickness;
            MiniRing.StrokeDashArray = new DoubleCollection { Math.Max(0.01, top.ProgressValue) * length, length };
        }

        _playing = playing;
        MiniMusic.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        MiniArt.Fill = art is null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        MiniArt.Visibility = art is null ? Visibility.Collapsed : Visibility.Visible;

        UpdateViz();
        if (!_alerting) Morph(IdleWidth(), IdleSize.Height);
    }

    void UpdateViz()
    {
        var run = _playing && IsVisible && SettingsService.Current.Visualizer;
        MiniBars.Visibility = SettingsService.Current.Visualizer ? Visibility.Visible : Visibility.Collapsed;
        if (run && !_vizTimer.IsEnabled) _vizTimer.Start();
        else if (!run && _vizTimer.IsEnabled) _vizTimer.Stop();
    }

    void VizTick(object? sender, EventArgs e)
    {
        var peak = Math.Min(1, (_peak?.Invoke() ?? 0) * 1.6);
        var t = Environment.TickCount64 / 1000.0;
        for (var i = 0; i < _bars.Length; i++)
        {
            var target = peak < 0.02 ? 0 : peak * (0.55 + 0.45 * Math.Sin(t * (5 + i * 1.9) + i));
            _bars[i] += (target - _bars[i]) * (target > _bars[i] ? 0.6 : 0.25);
            var bar = (System.Windows.Shapes.Rectangle)MiniBars.Children[i];
            var h = Math.Round(2 + _bars[i] * 10);
            if (Math.Abs(bar.Height - h) >= 1) bar.Height = h;
        }
    }

    // ---------- aviso urgente ----------

    public void Alert(LiveActivity a)
    {
        _alerting = true;
        Pill.Visibility = Visibility.Visible;
        AlertGlyph.Text = a.GlyphText;
        AlertTitle.Text = a.Title;
        AlertSubtitle.Text = Loc.T(a.Subtitle ?? "");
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
        Pill.BeginAnimation(OpacityProperty, IslandWindow.DwellFade());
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
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Settings.Anim(150)));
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

    Size _morphTarget;

    void Morph(double width, double height)
    {
        if (_morphTarget == new Size(width, height)) return;
        _morphTarget = new Size(width, height);
        var d = Settings.Anim(Settings.MorphMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(width, d) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(height, d) { EasingFunction = ease });
        Pill.CornerRadius = new CornerRadius(height / 2);
    }

    static void Fade(UIElement el, double to, int delayMs = 0) =>
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(to, Settings.Anim(Settings.FadeMs))
        {
            BeginTime = Settings.Anim(delayMs)
        });

    void OnThemeChanged(IslandTheme theme) =>
        Pill.Effect = theme.Shadow
            ? new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.12, Color = Color.FromRgb(0x2D, 0x4F, 0x1E) }
            : null;
}
