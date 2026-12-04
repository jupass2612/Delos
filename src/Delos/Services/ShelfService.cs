using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Delos.Services;

// bandeja de archivos: guarda la ruta (no copia el archivo) hasta que lo sueltes en otro lado
public static class ShelfService
{
    const int MaxItems = 30;
    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff" };

    public static ObservableCollection<ShelfItem> Items { get; } = new();

    public static void Load()
    {
        try
        {
            if (!File.Exists(AppPaths.Shelf)) return;
            var paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(AppPaths.Shelf)) ?? Array.Empty<string>();
            // los que ya no existen se descartan
            foreach (var p in paths.Where(Exists)) Items.Add(new ShelfItem(p));
        }
        catch { }
    }

    public static void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths.Where(Exists))
        {
            if (Items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            Items.Add(new ShelfItem(p));
        }
        while (Items.Count > MaxItems) Items.RemoveAt(0);
        Save();
    }

    public static void Remove(ShelfItem item)
    {
        Items.Remove(item);
        Save();
    }

    public static void Clear()
    {
        Items.Clear();
        Save();
    }

    // se llama despues de arrastrar: si se movio, ya no existe
    public static void Prune()
    {
        foreach (var gone in Items.Where(i => !Exists(i.Path)).ToList()) Items.Remove(gone);
        Save();
    }

    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(AppPaths.Shelf, JsonSerializer.Serialize(Items.Select(i => i.Path).ToArray()));
        }
        catch { }
    }

    internal static ImageSource? IconFor(string path)
    {
        // fotos: miniatura real
        if (ImageExt.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path);
                bmp.DecodePixelWidth = 112;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { }
        }

        // lo demas: el icono que usa el Explorador
        var info = new SHFILEINFO();
        var res = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
        if (res == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { DestroyIcon(info.hIcon); }
    }

    const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}

public sealed class ShelfItem
{
    public ShelfItem(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(Name)) Name = path;
        Icon = ShelfService.IconFor(path);
    }

    public string Path { get; }
    public string Name { get; }
    public ImageSource? Icon { get; }
}
