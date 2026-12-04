using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// Ctrl+Alt+C: una capa casi invisible en cada pantalla atrapa el clic;
// mientras mueves el cursor la isla enseña el color que hay debajo
public sealed class ColorPicker
{
    const string Id = "delos-color";

    readonly ActivityStore _store;
    readonly List<Window> _layers = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    Color _color;
    bool _hasColor;

    public bool Active => _layers.Count > 0;

    public ColorPicker(ActivityStore store)
    {
        _store = store;
        _timer.Tick += (_, _) => Track();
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
                SetWindowPos(hwnd, new IntPtr(-1), b.Left, b.Top, b.Width, b.Height, 0x0040);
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

        _layers.FirstOrDefault()?.Activate();
        _timer.Start();
        Track();
    }

    void Track()
    {
        if (!GetCursorPos(out var p)) return;
        var dc = GetDC(IntPtr.Zero);
        var raw = GetPixel(dc, p.X, p.Y);
        ReleaseDC(IntPtr.Zero, dc);
        if (raw == 0xFFFFFFFF) return;

        var c = Color.FromRgb((byte)(raw & 0xFF), (byte)((raw >> 8) & 0xFF), (byte)((raw >> 16) & 0xFF));
        if (_hasColor && c == _color) return;
        _color = c;
        _hasColor = true;

        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = Hex(c),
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
        var c = _color;
        var hex = Hex(c);
        var rgb = $"rgb({c.R}, {c.G}, {c.B})";
        Copy(hex);

        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = hex,
            Subtitle = $"Copiado · {rgb}",
            Glyph = "E790",
            Source = "delos.color",
            Kind = ActivityKinds.Info,
            Actions = new() { new() { Id = "hex", Label = "Copiar HEX" }, new() { Id = "rgb", Label = "Copiar RGB" } },
            Art = Swatch(c),
            Ttl = 20,
        }, action => Copy(action == "rgb" ? rgb : hex));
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
    }

    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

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

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
