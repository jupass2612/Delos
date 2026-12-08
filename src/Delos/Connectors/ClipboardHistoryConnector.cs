using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Delos.Services;

namespace Delos.Connectors;

// lo ultimo que copiaste; solo en memoria, al cerrar Delos se borra
public sealed class ClipboardHistoryConnector : Connector
{
    const int WM_CLIPBOARDUPDATE = 0x031D;
    const int MaxItems = 15;
    // las imagenes pesan, solo se guardan las ultimas
    const int MaxImages = 4;
    static readonly IntPtr HWND_MESSAGE = new(-3);

    public static ObservableCollection<ClipItem> Items { get; } = new();

    HwndSource? _sink;
    // para no volver a registrar lo que Delos mismo pone
    static bool _writing;

    public ClipboardHistoryConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        LoadPinned();
        _sink = new HwndSource(new HwndSourceParameters("DelosClipboardHistory") { ParentWindow = HWND_MESSAGE });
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
        // al apagar el historial se quitan de la lista, pero siguen guardados
        Items.Clear();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && !_writing)
            Application.Current?.Dispatcher.BeginInvoke(new Action(Capture), System.Windows.Threading.DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    void Capture()
    {
        if (!Running) return;
        IDataObject? data = null;
        for (var i = 0; i < 3 && data is null; i++)
        {
            try { data = Clipboard.GetDataObject(); }
            catch { Thread.Sleep(60); }
        }
        if (data is null || IsPrivate(data)) return;

        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                Add(ClipItem.FromFiles(files));
            else if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
                Add(ClipItem.FromText(text));
            else if (data.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is { } img)
            {
                // comprimir una captura grande tarda; se hace aparte y luego entra a la lista
                img.Freeze();
                var ui = TaskScheduler.FromCurrentSynchronizationContext();
                Task.Run(() => ClipItem.FromImage(img)).ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && Running) Add(t.Result);
                }, ui);
            }
        }
        catch { }
    }

    // los gestores de contraseñas marcan lo que copian para que nadie lo guarde
    static bool IsPrivate(IDataObject data)
    {
        try
        {
            var formats = data.GetFormats(false);
            if (formats.Contains("ExcludeClipboardContentFromMonitorProcessing") || formats.Contains("Clipboard Viewer Ignore"))
                return true;
            if (formats.Contains("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms)
            {
                var b = ms.ToArray();
                return b.Length >= 4 && BitConverter.ToInt32(b, 0) == 0;
            }
        }
        catch { }
        return false;
    }

    static void Add(ClipItem item)
    {
        // si ya estaba, sube al primer lugar
        var same = Items.FirstOrDefault(i => i.SameAs(item));
        // si ya esta fijado se queda como esta
        if (same is { Pinned: true }) return;
        if (same != null) Items.Remove(same);
        Items.Insert(0, item);

        // los fijados van arriba y no cuentan para el limite
        var pinned = Items.Count(i => i.Pinned);
        if (pinned > 0 && !item.Pinned)
        {
            Items.Remove(item);
            Items.Insert(pinned, item);
        }
        var loose = Items.Where(i => !i.Pinned).ToList();
        foreach (var old in loose.Skip(MaxItems)) Items.Remove(old);
        foreach (var old in loose.Where(i => i.IsImage).Skip(MaxImages)) Items.Remove(old);
    }

    // vuelve a poner el elemento en el portapapeles; paste = ademas lo pega en la app activa
    public static void Use(ClipItem item, bool paste)
    {
        _writing = true;
        try
        {
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    if (item.Files != null)
                    {
                        var list = new System.Collections.Specialized.StringCollection();
                        list.AddRange(item.Files);
                        Clipboard.SetFileDropList(list);
                    }
                    else if (item.LoadImage() is { } img) Clipboard.SetImage(img);
                    else Clipboard.SetText(item.Text ?? "");
                    break;
                }
                catch { Thread.Sleep(60); }
            }
        }
        finally
        {
            // el aviso del portapapeles llega despues; se suelta la bandera en la siguiente vuelta
            Application.Current?.Dispatcher.BeginInvoke(() => _writing = false, System.Windows.Threading.DispatcherPriority.Background);
        }

        // los fijados se quedan en su lugar
        if (!item.Pinned)
        {
            Items.Remove(item);
            Items.Insert(Items.Count(i => i.Pinned), item);
        }

        if (paste) SendCtrlV();
    }

    // Borrar respeta los fijados
    public static void Clear()
    {
        foreach (var i in Items.Where(i => !i.Pinned).ToList()) Items.Remove(i);
    }

    // ---------- fijados ----------

    public static void TogglePin(ClipItem item)
    {
        item.Pinned = !item.Pinned;
        Items.Remove(item);
        // fijado: hasta arriba; desfijado: debajo de los fijados
        Items.Insert(item.Pinned ? 0 : Items.Count(i => i.Pinned), item);
        SavePinned();
    }

    // se guardan cifrados con tu cuenta de Windows (pueden ser claves)
    static string PinnedPath => System.IO.Path.Combine(AppPaths.DataDir, "portapapeles-fijados.bin");

    sealed record PinnedDto(string? Text, string[]? Files);

    static void SavePinned()
    {
        try
        {
            var list = Items.Where(i => i.Pinned && !i.IsImage).Select(i => new PinnedDto(i.Text, i.Files)).ToList();
            Directory.CreateDirectory(AppPaths.DataDir);
            if (list.Count == 0)
            {
                if (File.Exists(PinnedPath)) File.Delete(PinnedPath);
                return;
            }
            var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(list);
            File.WriteAllBytes(PinnedPath, System.Security.Cryptography.ProtectedData.Protect(json, null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
        catch { }
    }

    static void LoadPinned()
    {
        try
        {
            if (!File.Exists(PinnedPath)) return;
            var json = System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(PinnedPath), null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            var list = System.Text.Json.JsonSerializer.Deserialize<List<PinnedDto>>(json) ?? new();
            var at = 0;
            foreach (var p in list)
            {
                var item = p.Files is { Length: > 0 } f ? ClipItem.FromFiles(f) : p.Text is { } t ? ClipItem.FromText(t) : null;
                if (item is null || Items.Any(i => i.SameAs(item))) continue;
                item.Pinned = true;
                Items.Insert(at++, item);
            }
        }
        catch { }
    }

    // la isla no roba el foco, asi que Ctrl+V cae en la app donde estabas
    static void SendCtrlV()
    {
        const byte VK_CONTROL = 0x11, VK_V = 0x56;
        const uint KEYUP = 2;
        keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
        keybd_event(VK_V, 0, 0, UIntPtr.Zero);
        keybd_event(VK_V, 0, KEYUP, UIntPtr.Zero);
        keybd_event(VK_CONTROL, 0, KEYUP, UIntPtr.Zero);
    }

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}

// un elemento del historial: texto, imagen o archivos
public sealed class ClipItem : System.ComponentModel.INotifyPropertyChanged
{
    bool _pinned;
    public bool Pinned
    {
        get => _pinned;
        set
        {
            _pinned = value;
            PropertyChanged?.Invoke(this, new(nameof(Pinned)));
        }
    }
    // las imagenes no se guardan en disco, no se pueden fijar
    public bool CanPin => !IsImage;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public string? Text { get; private init; }
    // las imagenes se guardan como PNG y solo se abren al pegar
    byte[]? _png;
    byte[]? _sig;
    public bool IsImage => _png != null;
    public string[]? Files { get; private init; }
    public ImageSource? Thumb { get; private init; }
    public DateTime Time { get; } = DateTime.Now;

    public string Preview { get; private init; } = "";
    public string Detail { get; private init; } = "";
    public string Glyph { get; private init; } = "";
    public bool HasThumb => Thumb != null;

    public static ClipItem FromText(string text)
    {
        // se puede pegar igual, pero no se enseña (por si compartes pantalla)
        if (SecretDetector.LooksSecret(text))
        {
            var t = text.Trim();
            return new ClipItem
            {
                Text = text,
                Preview = (t.Length > 4 ? t[..4] : "") + "••••••••••••",
                Detail = Loc.T($"Clave o token oculto · {DateTime.Now:HH:mm}"),
                Glyph = "\uE72E",
            };
        }

        // una sola linea para la lista
        var line = string.Join(" ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (line.Length > 120) line = line[..120] + "…";
        var isLink = Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
        return new ClipItem
        {
            Text = text,
            Preview = line,
            Detail = Loc.T($"{(isLink ? "Enlace" : "Texto")} · {DateTime.Now:HH:mm}"),
            Glyph = isLink ? "" : "",
        };
    }

    public static ClipItem FromImage(BitmapSource img)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        var png = ms.ToArray();

        // miniatura chica, decodificada ya a su tamaño
        var thumb = new BitmapImage();
        thumb.BeginInit();
        thumb.StreamSource = new MemoryStream(png);
        thumb.CacheOption = BitmapCacheOption.OnLoad;
        if (img.PixelWidth >= img.PixelHeight) thumb.DecodePixelWidth = Math.Min(96, img.PixelWidth);
        else thumb.DecodePixelHeight = Math.Min(96, img.PixelHeight);
        thumb.EndInit();
        thumb.Freeze();

        return new ClipItem
        {
            _png = png,
            _sig = Pixels(img),
            Thumb = thumb,
            Preview = Loc.T("Imagen"),
            Detail = $"{img.PixelWidth}×{img.PixelHeight} · {DateTime.Now:HH:mm}",
            Glyph = "",
        };
    }

    public static ClipItem FromFiles(string[] files) => new()
    {
        Files = files,
        Preview = files.Length == 1 ? Path.GetFileName(files[0].TrimEnd('\\')) : Loc.T($"{files.Length} archivos"),
        Detail = $"{(files.Length == 1 ? Path.GetDirectoryName(files[0]) : Path.GetFileName(files[0]) + "…")} · {DateTime.Now:HH:mm}",
        Glyph = "",
    };

    public bool SameAs(ClipItem other)
    {
        if (Text != null) return Text == other.Text;
        if (Files != null) return other.Files != null && Files.SequenceEqual(other.Files);
        // imagenes: mismo tamaño y mismos primeros pixeles
        return _sig != null && other._sig != null && Detail.Split(' ')[0] == other.Detail.Split(' ')[0] && _sig.SequenceEqual(other._sig);
    }

    public BitmapSource? LoadImage()
    {
        if (_png == null) return null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.StreamSource = new MemoryStream(_png);
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    static byte[] Pixels(BitmapSource b)
    {
        var stride = (b.PixelWidth * b.Format.BitsPerPixel + 7) / 8;
        var rows = Math.Min(8, b.PixelHeight);
        var buf = new byte[stride * rows];
        try { b.CopyPixels(new Int32Rect(0, 0, b.PixelWidth, rows), buf, stride, 0); } catch { }
        return buf;
    }
}
