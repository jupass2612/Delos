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

    public PrivacyConnector(ActivityStore store) : base(store) { }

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
            var apps = AppsInUse(w.Capability);
            if (apps.Count == 0)
            {
                Store.Remove(w.Id);
                continue;
            }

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

    // en uso = tiene fecha de inicio y la de fin esta en 0
    static List<string> AppsInUse(string capability)
    {
        var result = new List<string>();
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
                            result.Add(Path.GetFileNameWithoutExtension(exe.Replace('#', '\\')));
                    }
                }
                else if (InUse(sub))
                {
                    // apps de la tienda: MSTeams_8wekyb3d8bbwe -> MSTeams
                    result.Add(name.Split('_')[0]);
                }
            }
        }
        catch { }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static bool InUse(RegistryKey key) =>
        key.GetValue("LastUsedTimeStart") is long start && start > 0 &&
        key.GetValue("LastUsedTimeStop") is long stop && stop == 0;
}
