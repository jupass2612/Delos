using System.Diagnostics;
using Delos.Services;

namespace Delos.Connectors;

// conector interno: lee algo de Windows y lo pone en la isla
public abstract class Connector : IDisposable
{
    protected Connector(ActivityStore store) => Store = store;

    protected ActivityStore Store { get; }
    public bool Running { get; private set; }

    public void SetEnabled(bool enabled)
    {
        if (enabled == Running) return;
        Running = enabled;
        try
        {
            if (enabled) Start();
            else Stop();
        }
        catch
        {
            // un conector que falla no debe tumbar la isla
            Running = false;
        }
    }

    protected abstract void Start();
    protected abstract void Stop();

    protected static void OpenShell(string target, string? args = null)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? "" }); }
        catch { }
    }

    public void Dispose() => SetEnabled(false);
}

// prende y apaga los conectores segun Ajustes
public sealed class ConnectorManager : IDisposable
{
    readonly (Connector Connector, Func<UserSettings, bool> Enabled)[] _all;

    public ConnectorManager(ActivityStore store)
    {
        _all = new (Connector, Func<UserSettings, bool>)[]
        {
            (new DownloadsConnector(store), s => s.DownloadsConnector),
            (new BluetoothConnector(store), s => s.BluetoothConnector),
            (new PrivacyConnector(store), s => s.PrivacyConnector),
            (new MeetingsConnector(store), s => s.MeetingsConnector),
            (new OsdConnector(store), s => s.OsdConnector),
            (new BatteryConnector(store), s => s.BatteryConnector),
            (new NetworkConnector(store), s => s.NetworkConnector),
            (new ScreenshotConnector(store), s => s.ScreenshotConnector),
            (new ClipboardHistoryConnector(store), s => s.ClipboardConnector),
            (new CapsLockConnector(store), s => s.CapsLockConnector),
            (new PerformanceConnector(store), s => s.PerformanceConnector),
            (new WeatherConnector(store), s => s.WeatherConnector),
            (new MicConnector(store), s => s.MicConnector),
            (new ServersConnector(store), s => s.ServersConnector),
            (new GitHubConnector(store), s => s.GitHubConnector),
            (new WindowsUpdateConnector(store), s => s.WindowsUpdateConnector),
        };
        SettingsService.Changed += Apply;
        _ = StartStaggered();
    }

    // los que se notan primero (volumen, micro, privacidad) van antes; los de red al final
    static readonly Type[] Order =
    {
        typeof(OsdConnector), typeof(MicConnector), typeof(PrivacyConnector), typeof(CapsLockConnector),
        typeof(BatteryConnector), typeof(NetworkConnector), typeof(DownloadsConnector), typeof(ClipboardHistoryConnector),
        typeof(ScreenshotConnector), typeof(BluetoothConnector), typeof(MeetingsConnector), typeof(PerformanceConnector),
        typeof(WeatherConnector), typeof(ServersConnector), typeof(GitHubConnector), typeof(WindowsUpdateConnector),
    };

    bool _starting = true;

    static int Rank(Connector c)
    {
        var i = Array.IndexOf(Order, c.GetType());
        return i < 0 ? 99 : i;
    }

    // al arrancar no se prenden todos de golpe: uno cada que la PC esta libre
    async Task StartStaggered()
    {
        foreach (var (c, enabled) in _all.OrderBy(x => Rank(x.Connector)))
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            c.SetEnabled(enabled(SettingsService.Current));
            await Task.Delay(80);
        }
        _starting = false;
        UsageMonitor.MarkReady();
    }

    void Apply()
    {
        // mientras arranca, los que faltan se prenden en su turno
        if (_starting) return;
        foreach (var (c, enabled) in _all)
            c.SetEnabled(enabled(SettingsService.Current));
    }

    public void Dispose()
    {
        SettingsService.Changed -= Apply;
        foreach (var (c, _) in _all) c.Dispose();
    }
}
