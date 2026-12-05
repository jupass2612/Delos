using System.Diagnostics;
using System.Windows.Media;
using NAudio.CoreAudioApi;

namespace Delos.Services;

// volumen de cada app que tiene sonido (como el mezclador de Windows)
// se abre al pasar el cursor por la barra de volumen y se cierra con ella
public sealed class AudioMixer : IDisposable
{
    // una app puede tener varias sesiones (el navegador abre una por pestaña)
    public sealed class App
    {
        public required string Name { get; init; }
        public ImageSource? Icon { get; init; }
        public required List<AudioSessionControl> Sessions { get; init; }
        public float Volume => Sessions.Count == 0 ? 0 : Sessions.Max(s => s.SimpleAudioVolume.Volume);
        public bool Muted => Sessions.All(s => s.SimpleAudioVolume.Mute);
    }

    MMDeviceEnumerator? _enumerator;
    MMDevice? _device;

    public List<App> Apps { get; } = new();

    public static AudioMixer Open()
    {
        var m = new AudioMixer();
        try { m.Load(); } catch { }
        return m;
    }

    void Load()
    {
        _enumerator = new MMDeviceEnumerator();
        _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var manager = _device.AudioSessionManager;
        manager.RefreshSessions();
        var sessions = manager.Sessions;

        var groups = new Dictionary<string, (ImageSource? Icon, List<AudioSessionControl> List)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            try
            {
                if (s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
                string name;
                ImageSource? icon = null;
                if (s.IsSystemSoundsSession) name = "Sonidos del sistema";
                else
                {
                    var pid = (int)s.GetProcessID;
                    if (pid == 0 || pid == Environment.ProcessId) continue;
                    (name, icon) = Describe(pid);
                }
                if (!groups.TryGetValue(name, out var g)) groups[name] = g = (icon, new List<AudioSessionControl>());
                g.List.Add(s);
            }
            catch { }
        }

        // las que estan sonando primero; sonidos del sistema al final
        foreach (var (name, g) in groups
                     .OrderBy(k => k.Key == "Sonidos del sistema")
                     .ThenByDescending(k => k.Value.List.Any(x => x.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive))
                     .Take(5))
            Apps.Add(new App { Name = name, Icon = g.Icon, Sessions = g.List });
    }

    // nombre bonito ("Spotify", "Microsoft Teams") e icono del ejecutable
    static (string, ImageSource?) Describe(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            string? desc = null;
            try { desc = p.MainModule?.FileVersionInfo.FileDescription; } catch { }
            var name = !string.IsNullOrWhiteSpace(desc) ? desc.Trim() : p.ProcessName;
            return (name, path is null ? null : ShelfService.IconFor(path));
        }
        catch { return ($"Proceso {pid}", null); }
    }

    public static void SetVolume(App app, float level)
    {
        foreach (var s in app.Sessions)
        {
            try
            {
                s.SimpleAudioVolume.Volume = Math.Clamp(level, 0, 1);
                if (level > 0 && s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = false;
            }
            catch { }
        }
    }

    public static void ToggleMute(App app)
    {
        var mute = !app.Muted;
        foreach (var s in app.Sessions)
        {
            try { s.SimpleAudioVolume.Mute = mute; } catch { }
        }
    }

    public void Dispose()
    {
        foreach (var a in Apps)
            foreach (var s in a.Sessions)
                try { s.Dispose(); } catch { }
        Apps.Clear();
        _device?.Dispose();
        _enumerator?.Dispose();
    }
}
