using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// Ctrl+Alt+C: una capa casi invisible en cada pantalla atrapa el clic;
// junto al cursor va una lupa con los pixeles de alrededor y la isla enseña el color
public sealed class ColorPicker
{
    const string Id = "delos-color";
    // la lupa: 11×11 pixeles, cada uno de 12×12
    const int Span = 11;
    const int Cell = 12;

    readonly ActivityStore _store;
    readonly List<Window> _layers = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    Color _color;
    bool _hasColor;

    Window? _loupe;
    IntPtr _loupeHwnd;
    WriteableBitmap? _zoom;
    TextBlock? _loupeText;
    Border? _loupeSwatch;
    readonly System.Drawing.Bitmap _shot = new(Span, Span, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

    public bool Active => _layers.Count > 0;

    public ColorPicker(ActivityStore store)
    {
        _store = store;
        _timer.Tick += (_, _) => Track();
        ColorHistory.Load();
    }

    public void Start()
    {
        if (Active) return;
        _hasColor = false;

        // una capa por pantalla para no pelear con el DPI de cada una
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var b = screen.Bounds;
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                // casi transparente: se ve igual pero si recibe el clic
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = true,
                Cursor = Cursors.Cross,
                Left = 0, Top = 0, Width = 10, Height = 10,
            };
            w.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                // fuera de las capturas, asi no se mezcla con el color que leemos
                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
                SetWindowPos(hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
            };
            w.MouseLeftButtonDown += (_, e) => { e.Handled = true; Pick(); };
            w.MouseRightButtonDown += (_, e) => { e.Handled = true; Cancel(); };
            w.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) Cancel();
                else if (e.Key is Key.Enter or Key.Space) Pick();
            };
            _layers.Add(w);
            w.Show();
        }

        ShowLoupe();
        _layers.FirstOrDefault()?.Activate();
        _timer.Start();
        Track();
    }

    // ---------- lupa ----------

    void ShowLoupe()
    {
        _zoom = new WriteableBitmap(Span, Span, 96, 96, PixelFormats.Bgra32, null);
        var size = Span * Cell;

        var image = new Image { Source = _zoom, Width = size, Height = size, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

        // cuadricula: una linea por pixel
        var grid = new Rectangle
        {
            Width = size, Height = size,
            Fill = new DrawingBrush(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)), 1),
                new RectangleGeometry(new Rect(0, 0, Cell, Cell))))
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, Cell, Cell), ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, Cell, Cell), ViewboxUnits = BrushMappingMode.Absolute,
            },
        };

        // el pixel del centro: el que se toma
        var center = Span / 2 * Cell;
        var target = new Grid { Width = Cell + 2, Height = Cell + 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(center - 1, center - 1, 0, 0) };
        target.Children.Add(new Rectangle { Stroke = Brushes.Black, StrokeThickness = 1 });
        target.Children.Add(new Rectangle { Stroke = Brushes.White, StrokeThickness = 1, Margin = new Thickness(1) });

        var pixels = new Grid { Width = size, Height = size, Clip = new RectangleGeometry(new Rect(0, 0, size, size), 10, 10) };
        pixels.Children.Add(image);
        pixels.Children.Add(grid);
        pixels.Children.Add(target);

        _loupeSwatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0) };
        _loupeText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _loupeText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 2) };
        label.Children.Add(_loupeSwatch);
        label.Children.Add(_loupeText);

        var stack = new StackPanel();
        stack.Children.Add(pixels);
        stack.Children.Add(label);

        var card = new Border { Padding = new Thickness(6), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "IslandBg");
        card.SetResourceReference(Border.BorderBrushProperty, "IslandBorder");

        _loupe = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            SizeToContent = SizeToContent.WidthAndHeight,
            IsHitTestVisible = false,
            Content = card,
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont"),
        };
        _loupe.SourceInitialized += (_, _) =>
        {
            _loupeHwnd = new WindowInteropHelper(_loupe).Handle;
            var ex = GetWindowLong(_loupeHwnd, GWL_EXSTYLE);
            // no recibe clics ni foco, y no sale en lo que leemos de la pantalla
            SetWindowLong(_loupeHwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            SetWindowDisplayAffinity(_loupeHwnd, WDA_EXCLUDEFROMCAPTURE);
        };
        _loupe.Show();
    }

    // copia los 11×11 pixeles alrededor del cursor a la lupa y la acomoda junto al cursor
    void UpdateLoupe(POINT p)
    {
        if (_zoom is null || _loupe is null) return;
        try
        {
            using (var g = System.Drawing.Graphics.FromImage(_shot))
                g.CopyFromScreen(p.X - Span / 2, p.Y - Span / 2, 0, 0, new System.Drawing.Size(Span, Span));
            var data = _shot.LockBits(new System.Drawing.Rectangle(0, 0, Span, Span), System.Drawing.Imaging.ImageLockMode.ReadOnly, _shot.PixelFormat);
            try { _zoom.WritePixels(new Int32Rect(0, 0, Span, Span), data.Scan0, data.Stride * Span, data.Stride); }
            finally { _shot.UnlockBits(data); }
        }
        catch { }

        if (_loupeHwnd == IntPtr.Zero) return;
        // abajo a la derecha del cursor; si no cabe, del otro lado
        var dpi = VisualTreeHelper.GetDpi(_loupe);
        var w = (int)(_loupe.ActualWidth * dpi.DpiScaleX);
        var h = (int)(_loupe.ActualHeight * dpi.DpiScaleY);
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).Bounds;
        var gap = (int)(24 * dpi.DpiScaleX);
        var x = p.X + gap + w > area.Right ? p.X - gap - w : p.X + gap;
        var y = p.Y + gap + h > area.Bottom ? p.Y - gap - h : p.Y + gap;
        SetWindowPos(_loupeHwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // ---------- tomar el color ----------

    void Track()
    {
        if (!GetCursorPos(out var p)) return;
        UpdateLoupe(p);

        var dc = GetDC(IntPtr.Zero);
        var raw = GetPixel(dc, p.X, p.Y);
        ReleaseDC(IntPtr.Zero, dc);
        if (raw == 0xFFFFFFFF) return;

        var c = Color.FromRgb((byte)(raw & 0xFF), (byte)((raw >> 8) & 0xFF), (byte)((raw >> 16) & 0xFF));
        if (_hasColor && c == _color) return;
        _color = c;
        _hasColor = true;

        var text = ColorFormats.Format(c, ColorFormats.Current);
        if (_loupeText != null) _loupeText.Text = text;
        if (_loupeSwatch != null) _loupeSwatch.Background = new SolidColorBrush(c);

        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = text,
            Subtitle = "Clic para tomarlo · Esc cancela",
            Glyph = "E790",
            Source = "delos.color",
            Kind = ActivityKinds.Osd,
            Actions = new(),
            Art = Swatch(c),
            Ttl = 0,
        }, null);
    }

    void Pick()
    {
        Track();
        Close();
        if (!_hasColor) return;
        ColorHistory.Add(_color);
        ShowPicked(_color);
    }

    // tambien desde los colores recientes: copia en el formato de siempre y deja los demas a un clic
    public void ShowPicked(Color c)
    {
        var current = ColorFormats.Current;
        Copy(ColorFormats.Format(c, current));

        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = ColorFormats.Format(c, "hex"),
            Subtitle = $"Copiado · {ColorFormats.Format(c, current)}",
            Glyph = "E790",
            Source = "delos.color",
            Kind = ActivityKinds.Info,
            // el formato que elijas se queda como el de siempre
            Actions = ColorFormats.All.Select(f => new ActivityAction { Id = f, Label = ColorFormats.Label(f) }).ToList(),
            Art = Swatch(c),
            Ttl = 20,
        }, format =>
        {
            ColorFormats.Current = format;
            ShowPicked(c);
        });
    }

    void Cancel()
    {
        Close();
        _store.Remove(Id);
    }

    void Close()
    {
        _timer.Stop();
        foreach (var w in _layers) w.Close();
        _layers.Clear();
        _loupe?.Close();
        _loupe = null;
        _loupeHwnd = IntPtr.Zero;
    }

    static void Copy(string text)
    {
        for (var i = 0; i < 3; i++)
        {
            try { Clipboard.SetText(text); return; }
            catch { Thread.Sleep(60); }
        }
    }

    // cuadrito del color para la isla
    static ImageSource Swatch(Color c)
    {
        var d = new DrawingImage(new GeometryDrawing(new SolidColorBrush(c), null, new RectangleGeometry(new Rect(0, 0, 28, 28))));
        d.Freeze();
        return d;
    }

    const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010;
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}

// formatos para copiar; el ultimo que elijas se queda
public static class ColorFormats
{
    public static readonly string[] All = { "hex", "rgb", "hsl", "wpf", "argb" };

    public static string Current
    {
        get => All.Contains(SettingsService.Current.ColorFormat) ? SettingsService.Current.ColorFormat : "hex";
        set => SettingsService.Update(s => s.ColorFormat = value);
    }

    public static string Label(string f) => f switch
    {
        "rgb" => "RGB",
        "hsl" => "HSL",
        "wpf" => "WPF",
        "argb" => "ARGB",
        _ => "HEX",
    };

    public static string Format(Color c, string f) => f switch
    {
        "rgb" => $"rgb({c.R}, {c.G}, {c.B})",
        "hsl" => Hsl(c),
        "wpf" => $"Color.FromRgb({c.R}, {c.G}, {c.B})",
        "argb" => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}",
        _ => $"#{c.R:X2}{c.G:X2}{c.B:X2}",
    };

    static string Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = 0, s = 0, l = (max + min) / 2;
        if (max != min)
        {
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
}

// los ultimos 10 colores que tomaste (se guardan en colores.json)
public static class ColorHistory
{
    const int Max = 10;
    public static ObservableCollection<ColorEntry> Items { get; } = new();
    static bool _loaded;
    static string PathFile => System.IO.Path.Combine(AppPaths.DataDir, "colores.json");

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(PathFile)) return;
            foreach (var hex in JsonSerializer.Deserialize<string[]>(File.ReadAllText(PathFile)) ?? Array.Empty<string>())
                if (ColorConverter.ConvertFromString(hex) is Color c) Items.Add(new ColorEntry(c));
        }
        catch { }
    }

    public static void Add(Color c)
    {
        foreach (var same in Items.Where(i => i.Color == c).ToList()) Items.Remove(same);
        Items.Insert(0, new ColorEntry(c));
        while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
        Save();
    }

    public static void Clear()
    {
        Items.Clear();
        Save();
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(PathFile, JsonSerializer.Serialize(Items.Select(i => i.Hex).ToArray()));
        }
        catch { }
    }
}

public sealed class ColorEntry
{
    public ColorEntry(Color c)
    {
        Color = c;
        Brush = new SolidColorBrush(c);
        Brush.Freeze();
    }

    public Color Color { get; }
    public SolidColorBrush Brush { get; }
    public string Hex => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";
}
