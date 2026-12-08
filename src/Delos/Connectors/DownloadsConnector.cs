using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// vigila Descargas y la carpeta que tenga configurada cada navegador: Chrome/Edge/Brave (.crdownload) y Firefox (.part)
public sealed class DownloadsConnector : Connector
{
    static readonly string[] PartialExt = { ".crdownload", ".part", ".partial" };

    // una por carpeta
    readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer _sizeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    // si cambias la carpeta en el navegador se nota a los 2 min
    readonly DispatcherTimer _rescanTimer = new() { Interval = TimeSpan.FromMinutes(2) };

    // archivo parcial -> id de la actividad
    readonly Dictionary<string, string> _active = new(StringComparer.OrdinalIgnoreCase);

    public DownloadsConnector(ActivityStore store) : base(store)
    {
        _sizeTimer.Tick += (_, _) => UpdateSizes();
        _rescanTimer.Tick += (_, _) => SyncWatchers();
    }

    static string DownloadsFolder()
    {
        if (Interop.NativeMethods.SHGetKnownFolderPath(Interop.NativeMethods.FOLDERID_Downloads, 0, IntPtr.Zero, out var path) == 0)
            return path;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    protected override void Start()
    {
        SyncWatchers();
        _rescanTimer.Start();
    }

    // agrega las carpetas nuevas y suelta las que ya no se usan
    void SyncWatchers()
    {
        var wanted = Folders();
        foreach (var gone in _watchers.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _watchers[gone].Dispose();
            _watchers.Remove(gone);
        }
        foreach (var dir in wanted.Where(d => !_watchers.ContainsKey(d)))
        {
            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    NotifyFilter = NotifyFilters.FileName,
                    IncludeSubdirectories = false,
                };
                // eventos llegan en otro hilo; todo se atiende en el de UI
                w.Created += (_, e) => Ui(() => OnCreated(e.FullPath));
                w.Renamed += (_, e) => Ui(() => OnRenamed(e.OldFullPath, e.FullPath));
                w.Deleted += (_, e) => Ui(() => OnDeleted(e.FullPath));
                w.EnableRaisingEvents = true;
                _watchers[dir] = w;
            }
            catch { /* carpeta de red desconectada, sin permisos... */ }
        }
    }

    // Descargas + donde guarda cada navegador (y la ultima carpeta de "Guardar como")
    static HashSet<string> Folders()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DownloadsFolder() };
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        // navegadores Chromium: cada perfil tiene su archivo Preferences
        var chromium = new[]
        {
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            Path.Combine(local, "Vivaldi", "User Data"),
            Path.Combine(roaming, "Opera Software", "Opera Stable"),
            Path.Combine(roaming, "Opera Software", "Opera GX Stable"),
        };
        foreach (var root in chromium.Where(Directory.Exists))
        {
            var prefs = new List<string> { Path.Combine(root, "Preferences") };
            try { prefs.AddRange(Directory.GetDirectories(root).Select(d => Path.Combine(d, "Preferences"))); } catch { }
            foreach (var file in prefs.Where(File.Exists)) foreach (var d in Cached(file, ReadChromium)) AddDir(d, set);
        }

        // Firefox: browser.download.dir en prefs.js
        var ff = Path.Combine(roaming, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff))
        {
            foreach (var file in Directory.GetDirectories(ff).Select(d => Path.Combine(d, "prefs.js")).Where(File.Exists))
                foreach (var d in Cached(file, ReadFirefox)) AddDir(d, set);
        }
        return set;
    }

    // lo que ya se leyo de cada archivo; solo se vuelve a leer si cambio
    static readonly Dictionary<string, (DateTime Time, List<string> Dirs)> _prefs = new(StringComparer.OrdinalIgnoreCase);

    static List<string> Cached(string file, Func<string, List<string>> read)
    {
        DateTime time;
        try { time = File.GetLastWriteTimeUtc(file); } catch { return new(); }
        if (_prefs.TryGetValue(file, out var c) && c.Time == time) return c.Dirs;
        var dirs = read(file);
        _prefs[file] = (time, dirs);
        return dirs;
    }

    static List<string> ReadFirefox(string file)
    {
        var list = new List<string>();
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var m = Regex.Match(new StreamReader(fs).ReadToEnd(), "user_pref\\(\"browser\\.download\\.dir\",\\s*\"(.+?)\"\\);");
            if (m.Success) list.Add(Regex.Unescape(m.Groups[1].Value));
        }
        catch { }
        return list;
    }

    static List<string> ReadChromium(string file)
    {
        var list = new List<string>();
        try
        {
            // el navegador lo tiene abierto; se lee compartido
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            foreach (var (section, key) in new[] { ("download", "default_directory"), ("savefile", "default_directory") })
            {
                if (doc.RootElement.TryGetProperty(section, out var sec) && sec.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                    list.Add(v.GetString()!);
            }
        }
        catch { }
        return list;
    }

    static void AddDir(string? dir, HashSet<string> set)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            var full = Path.GetFullPath(dir.Trim());
            if (Directory.Exists(full)) set.Add(full.Length > 3 ? full.TrimEnd('\\') : full);
        }
        catch { }
    }

    protected override void Stop()
    {
        _rescanTimer.Stop();
        foreach (var w in _watchers.Values) w.Dispose();
        _watchers.Clear();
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
