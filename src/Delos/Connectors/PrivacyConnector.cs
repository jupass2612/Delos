using System.IO;
using System.Windows;
using Delos.Models;
using Delos.Services;
using Microsoft.Win32;
using static Delos.Interop.NativeMethods;

namespace Delos.Connectors;

// avisa cuando alguna app usa el micrófono o la cámara
// lee lo mismo que el indicador de privacidad de Windows (sin polling: espera cambios del registro)
public sealed class PrivacyConnector : Connector
{
    const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    static readonly (string Capability, string Id, string Title, string Glyph)[] Watched =
    {
        ("microphone", "privacy-mic", "Micrófono en uso", "E720"),
        ("webcam", "privacy-cam", "Cámara en uso", "E714"),
    };

    CancellationTokenSource? _cts;

    // apps de llamadas: con el micro en uso se ve "En llamada · 12:34"
    static readonly (string Match, string Name, string? Open)[] CallApps =
    {
        ("MSTeams", "Teams", "msteams:"), ("ms-teams", "Teams", "msteams:"), ("Teams", "Teams", "msteams:"),
        ("Zoom", "Zoom", null), ("CiscoCollabHost", "Webex", null), ("webex", "Webex", null), ("Slack", "Slack", null),
        ("Discord", "Discord", null), ("Skype", "Skype", null), ("WhatsApp", "WhatsApp", null), ("Telegram", "Telegram", null),
        // en el navegador casi siempre es Meet o Teams web
        ("chrome", "Chrome", null), ("msedge", "Edge", null), ("brave", "Brave", null), ("firefox", "Firefox", null),
    };

    // la llamada se refresca cada segundo para el contador
    readonly System.Windows.Threading.DispatcherTimer _callTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    (string Name, string? Open, DateTime Since)? _call;

    public PrivacyConnector(ActivityStore store) : base(store)
    {
        _callTimer.Tick += (_, _) => ShowCall();
        // si silencias con el atajo o desde Teams, el boton cambia
        MicConnector.Changed += () => { if (_call != null) ShowCall(); };
    }

    protected override void Start()
    {
        _cts = new CancellationTokenSource();
        foreach (var w in Watched)
        {
            var token = _cts.Token;
            var thread = new Thread(() => WatchLoop(w.Capability, token)) { IsBackground = true, Name = $"Delos {w.Capability}" };
            thread.Start();
        }
        Ui(Scan);
    }

    protected override void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _callTimer.Stop();
        _call = null;
        foreach (var w in Watched) Store.Remove(w.Id);
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    // espera a que cambie el registro y vuelve a revisar
    void WatchLoop(string capability, CancellationToken token)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{Root}\{capability}");
            if (key is null) return;
            using var changed = new AutoResetEvent(false);

            while (!token.IsCancellationRequested)
            {
                if (RegNotifyChangeKeyValue(key.Handle, true, REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_CHANGE_NAME, changed.SafeWaitHandle, true) != 0)
                    return;
                // despierta por cambio o cada 30 s para revisar si se cancelo
                if (WaitHandle.WaitAny(new[] { changed, token.WaitHandle }, TimeSpan.FromSeconds(30)) == 0)
                    Ui(Scan);
            }
        }
        catch { /* sin acceso al registro, el conector queda quieto */ }
    }

    void Scan()
    {
        if (!Running) return;
        foreach (var w in Watched)
        {
            var used = AppsInUse(w.Capability);
            var apps = used.Select(a => a.Name).ToList();
            if (apps.Count == 0)
            {
                if (w.Id == "privacy-mic") EndCall();
                Store.Remove(w.Id);
                continue;
            }

            // micro en una app de llamadas: es una llamada
            if (w.Id == "privacy-mic" && FindCall(used) is { } call)
            {
                _call = call;
                ShowCall();
                _callTimer.Start();
                continue;
            }
            if (w.Id == "privacy-mic") EndCall();

            Store.UpsertLocal(new ActivityRequest
            {
                Id = w.Id,
                Title = w.Title,
                Subtitle = string.Join(", ", apps),
                Glyph = w.Glyph,
                Source = "delos.privacidad",
                Open = w.Id == "privacy-mic" ? "ms-settings:privacy-microphone" : "ms-settings:privacy-webcam",
                Kind = ActivityKinds.Privacy,
            }, null);
        }
    }

    static (string, string?, DateTime)? FindCall(List<(string Name, DateTime Since)> used)
    {
        foreach (var c in CallApps)
            foreach (var u in used)
                if (u.Name.Contains(c.Match, StringComparison.OrdinalIgnoreCase))
                    return (c.Name, c.Open, u.Since);
        return null;
    }

    void ShowCall()
    {
        if (!Running || _call is not { } c) return;
        var t = DateTime.UtcNow - c.Since;
        if (t < TimeSpan.Zero || t > TimeSpan.FromHours(12)) t = TimeSpan.Zero;
        var clock = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        var muted = MicConnector.IsMuted;
        Store.UpsertLocal(new ActivityRequest
        {
            // mismo id que "micro en uso": asi la isla enseña las barritas de tu voz
            Id = "privacy-mic",
            Title = $"En llamada · {clock}",
            Subtitle = muted ? $"{c.Name} · micrófono silenciado" : c.Name,
            Glyph = "E717",
            Source = "delos.llamada",
            Kind = ActivityKinds.Privacy,
            Open = c.Open ?? "ms-settings:privacy-microphone",
            Actions = SettingsService.Current.MicConnector
                ? new() { new() { Id = "mute", Label = muted ? "Activar micro" : "Silenciar" } }
                : new(),
        }, action =>
        {
            if (action == "mute") MicConnector.Toggle();
        });
    }

    void EndCall()
    {
        _callTimer.Stop();
        _call = null;
    }

    // en uso = tiene fecha de inicio y la de fin esta en 0
    static List<(string Name, DateTime Since)> AppsInUse(string capability)
    {
        var result = new List<(string Name, DateTime Since)>();
        try
        {
            using var cap = Registry.CurrentUser.OpenSubKey($@"{Root}\{capability}");
            if (cap is null) return result;

            foreach (var name in cap.GetSubKeyNames())
            {
                using var sub = cap.OpenSubKey(name);
                if (sub is null) continue;

                if (name == "NonPackaged")
                {
                    // apps normales: el nombre es la ruta con # en vez de \
                    foreach (var exe in sub.GetSubKeyNames())
                    {
                        using var app = sub.OpenSubKey(exe);
                        if (app is not null && InUse(app))
                            result.Add((Path.GetFileNameWithoutExtension(exe.Replace('#', '\\')), Since(app)));
                    }
                }
                else if (InUse(sub))
                {
                    // apps de la tienda: MSTeams_8wekyb3d8bbwe -> MSTeams
                    result.Add((name.Split('_')[0], Since(sub)));
                }
            }
        }
        catch { }
        return result.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(x => x.Since).First()).ToList();
    }

    // desde cuando lo usa (FILETIME en el registro)
    static DateTime Since(RegistryKey key) =>
        key.GetValue("LastUsedTimeStart") is long start && start > 0 ? DateTime.FromFileTimeUtc(start) : DateTime.UtcNow;

    static bool InUse(RegistryKey key) =>
        key.GetValue("LastUsedTimeStart") is long start && start > 0 &&
        key.GetValue("LastUsedTimeStop") is long stop && stop == 0;
}
