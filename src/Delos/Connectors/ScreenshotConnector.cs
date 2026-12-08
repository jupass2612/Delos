using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// después de Win+Shift+S muestra la miniatura con Guardar y Abrir
// escucha el portapapeles y solo reacciona si la imagen la puso la herramienta de recortes
public sealed class ScreenshotConnector : Connector
{
    const string Id = "delos-captura";
    const int WM_CLIPBOARDUPDATE = 0x031D;
    static readonly IntPtr HWND_MESSAGE = new(-3);
    static readonly string[] SnipApps = { "ScreenClippingHost", "SnippingTool", "ScreenSketch" };

    HwndSource? _sink;

    public ScreenshotConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        // ventana invisible solo para recibir el aviso del portapapeles
        _sink = new HwndSource(new HwndSourceParameters("DelosClipboard") { ParentWindow = HWND_MESSAGE });
        _sink.AddHook(WndProc);
        AddClipboardFormatListener(_sink.Handle);
    }

    protected override void Stop()
    {
        if (_sink != null)
        {
            RemoveClipboardFormatListener(_sink.Handle);
            _sink.RemoveHook(WndProc);
            _sink.Dispose();
            _sink = null;
        }
        Store.Remove(Id);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && FromSnippingTool())
            // el portapapeles puede estar ocupado un instante; se lee un poco despues
            Application.Current?.Dispatcher.BeginInvoke(new Action(ShowCapture), System.Windows.Threading.DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    static bool FromSnippingTool()
    {
        try
        {
            var owner = GetClipboardOwner();
            if (owner == IntPtr.Zero) return false;
            Interop.NativeMethods.GetWindowThreadProcessId(owner, out var pid);
            var name = Process.GetProcessById((int)pid).ProcessName;
            return SnipApps.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    // la isla la enseña chiquita; no hace falta guardar la captura completa ahi
    static BitmapSource Thumb(BitmapSource image)
    {
        var scale = Math.Min(1, 96.0 / Math.Min(image.PixelWidth, image.PixelHeight));
        var small = new WriteableBitmap(new TransformedBitmap(image, new ScaleTransform(scale, scale)));
        small.Freeze();
        return small;
    }

    void ShowCapture()
    {
        BitmapSource? image = null;
        for (var i = 0; i < 3 && image is null; i++)
        {
            try { if (Clipboard.ContainsImage()) image = Clipboard.GetImage(); }
            catch { Thread.Sleep(80); }
        }
        if (image is null) return;
        image.Freeze();

        Store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = "Captura copiada",
            Subtitle = $"{image.PixelWidth}×{image.PixelHeight} · lista para pegar",
            Glyph = "E722",
            Source = "delos.capturas",
            Kind = ActivityKinds.Info,
            Actions = new() { new() { Id = "save", Label = "Guardar" }, new() { Id = "open", Label = "Abrir" } },
            Ttl = 10,
            Art = Thumb(image),
        }, action =>
        {
            if (action == "save")
            {
                var path = SavePng(image, ScreenshotsFolder());
                if (path != null) OpenShell("explorer.exe", $"/select,\"{path}\"");
            }
            else if (SavePng(image, Path.Combine(Path.GetTempPath(), "Delos")) is { } temp)
            {
                // se abre con el editor de imagenes de Windows
                OpenShell(temp);
            }
        });
    }

    // la misma carpeta donde Windows guarda las capturas
    static string ScreenshotsFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    static string? SavePng(BitmapSource image, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"Captura {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var fs = File.Create(path);
            encoder.Save(fs);
            return path;
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
}
