using System.IO;
using System.Windows;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// vigila la carpeta Descargas: Chrome/Edge (.crdownload) y Firefox (.part)
public sealed class DownloadsConnector : Connector
{
    static readonly string[] PartialExt = { ".crdownload", ".part", ".partial" };

    FileSystemWatcher? _watcher;
    readonly DispatcherTimer _sizeTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    // archivo parcial -> id de la actividad
    readonly Dictionary<string, string> _active = new(StringComparer.OrdinalIgnoreCase);

    public DownloadsConnector(ActivityStore store) : base(store)
    {
        _sizeTimer.Tick += (_, _) => UpdateSizes();
    }

    static string DownloadsFolder()
    {
        if (Interop.NativeMethods.SHGetKnownFolderPath(Interop.NativeMethods.FOLDERID_Downloads, 0, IntPtr.Zero, out var path) == 0)
            return path;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    protected override void Start()
    {
        _watcher = new FileSystemWatcher(DownloadsFolder())
        {
            NotifyFilter = NotifyFilters.FileName,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true,
        };
        // eventos llegan en otro hilo; todo se atiende en el de UI
        _watcher.Created += (_, e) => Ui(() => OnCreated(e.FullPath));
        _watcher.Renamed += (_, e) => Ui(() => OnRenamed(e.OldFullPath, e.FullPath));
        _watcher.Deleted += (_, e) => Ui(() => OnDeleted(e.FullPath));
    }

    protected override void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        _sizeTimer.Stop();
        foreach (var id in _active.Values) Store.Remove(id);
        _active.Clear();
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    static bool IsPartial(string path) => PartialExt.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    static string FinalName(string partial)
    {
        var name = Path.GetFileName(partial);
        foreach (var x in PartialExt)
            if (name.EndsWith(x, StringComparison.OrdinalIgnoreCase)) name = name[..^x.Length];
        // Chrome usa "Unconfirmed 1234" mientras pregunta donde guardar
        return name.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) ? "Descarga nueva" : name;
    }

    void OnCreated(string path)
    {
        if (!IsPartial(path) || _active.ContainsKey(path)) return;
        var id = $"dl-{Guid.NewGuid():N}"[..11];
        _active[path] = id;
        Push(id, FinalName(path), "Descargando…", null);
        _sizeTimer.Start();
    }

    void OnRenamed(string oldPath, string newPath)
    {
        if (!_active.Remove(oldPath, out var id))
        {
            OnCreated(newPath);
            return;
        }

        // parcial -> parcial: Chrome ya sabe el nombre real
        if (IsPartial(newPath))
        {
            _active[newPath] = id;
            Push(id, FinalName(newPath), null, null);
            return;
        }

        Finish(id, newPath);
    }

    void OnDeleted(string path)
    {
        if (!_active.Remove(path, out var id)) return;

        // Firefox borra el .part y deja el archivo final
        var final = Path.Combine(Path.GetDirectoryName(path)!, FinalName(path));
        if (File.Exists(final) && new FileInfo(final).Length > 0) Finish(id, final);
        else Store.Remove(id); // se cancelo

        if (_active.Count == 0) _sizeTimer.Stop();
    }

    void Finish(string id, string finalPath)
    {
        if (_active.Count == 0) _sizeTimer.Stop();
        Store.UpsertLocal(new ActivityRequest
        {
            Id = id,
            Title = Path.GetFileName(finalPath),
            Subtitle = "Descarga lista",
            Glyph = "E896",
            Source = "delos.descargas",
            Kind = ActivityKinds.Info,
            // clic: la carpeta con el archivo seleccionado
            Open = finalPath,
            Actions = new() { new() { Id = "open", Label = "Abrir" }, new() { Id = "show", Label = "Mostrar" } },
            Ttl = 10,
        }, action =>
        {
            if (action == "open") OpenShell(finalPath);
            else OpenShell("explorer.exe", $"/select,\"{finalPath}\"");
            Store.Remove(id);
        });
    }

    void UpdateSizes()
    {
        foreach (var (path, id) in _active.ToList())
        {
            try
            {
                var mb = new FileInfo(path).Length / 1024d / 1024d;
                Push(id, null, $"{mb:0.0} MB descargados", null);
            }
            catch { /* el archivo cambio de nombre entre ticks */ }
        }
    }

    void Push(string id, string? title, string? subtitle, double? progress) =>
        Store.UpsertLocal(new ActivityRequest
        {
            Id = id,
            Title = title,
            Subtitle = subtitle,
            Progress = progress,
            Glyph = "E896",
            Source = "delos.descargas",
            Kind = ActivityKinds.Progress,
            Open = DownloadsFolder(),
        }, null);
}
