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
        Apply();
    }

    void Apply()
    {
        foreach (var (c, enabled) in _all)
            c.SetEnabled(enabled(SettingsService.Current));
    }

    public void Dispose()
    {
        SettingsService.Changed -= Apply;
        foreach (var (c, _) in _all) c.Dispose();
    }
}
