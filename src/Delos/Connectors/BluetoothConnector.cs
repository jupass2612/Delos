using System.Windows;
using Delos.Models;
using Delos.Services;
using Windows.Devices.Enumeration;

namespace Delos.Connectors;

// avisa cuando se conecta o desconecta un dispositivo Bluetooth (audífonos, etc.)
public sealed class BluetoothConnector : Connector
{
    // Bluetooth clasico y Bluetooth LE ya emparejados
    const string Aqs = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
                       "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\") AND " +
                       "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
    const string IsConnectedProp = "System.Devices.Aep.IsConnected";

    DeviceWatcher? _watcher;
    readonly Dictionary<string, (string Name, bool Connected)> _devices = new();
    bool _ready;

    public BluetoothConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        _ready = false;
        _watcher = DeviceInformation.CreateWatcher(Aqs, new[] { IsConnectedProp }, DeviceInformationKind.AssociationEndpoint);
        _watcher.Added += (_, d) => Ui(() => _devices[d.Id] = (d.Name, IsConnected(d.Properties)));
        _watcher.Updated += (_, u) => Ui(() => OnUpdated(u));
        _watcher.Removed += (_, u) => Ui(() => _devices.Remove(u.Id));
        // lo que ya estaba conectado al abrir no se anuncia
        _watcher.EnumerationCompleted += (_, _) => Ui(() => _ready = true);
        _watcher.Start();
    }

    protected override void Stop()
    {
        if (_watcher is { Status: DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted })
            _watcher.Stop();
        _watcher = null;
        _devices.Clear();
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    static bool IsConnected(IReadOnlyDictionary<string, object> props) =>
        props.TryGetValue(IsConnectedProp, out var v) && v is bool b && b;

    void OnUpdated(DeviceInformationUpdate u)
    {
        if (!_devices.TryGetValue(u.Id, out var dev) || !u.Properties.ContainsKey(IsConnectedProp)) return;

        var now = IsConnected(u.Properties);
        _devices[u.Id] = (dev.Name, now);
        if (!_ready || now == dev.Connected) return;

        var id = $"bt-{u.Id.GetHashCode():X}";
        Store.UpsertLocal(new ActivityRequest
        {
            Id = id,
            Title = dev.Name,
            Subtitle = now ? "Conectado" : "Se desconectó",
            Glyph = "E702",
            Source = "delos.bluetooth",
            Open = "ms-settings:bluetooth",
            Kind = ActivityKinds.Info,
            Ttl = 5,
        }, null);

        if (now) _ = ShowBatteryAsync(u.Id, id, dev.Name);
    }

    // los audifonos mandan la bateria unos segundos despues de conectarse
    async Task ShowBatteryAsync(string aepId, string id, string name)
    {
        int? level = null;
        foreach (var wait in new[] { 2, 4, 8 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            level = await BatteryAsync(aepId);
            if (level != null || !Running) break;
        }
        if (level is not { } pct || !Running) return;

        var low = pct <= 15;
        Store.UpsertLocal(new ActivityRequest
        {
            Id = id,
            Title = name,
            Subtitle = low ? $"Batería baja · {pct} %" : $"Conectado · {pct} %",
            Progress = pct / 100.0,
            Glyph = "E702",
            Source = "delos.bluetooth",
            Open = "ms-settings:bluetooth",
            Kind = low ? ActivityKinds.Overdue : ActivityKinds.Info,
            Ttl = low ? 10 : 5,
        }, null);
    }

    // la bateria la publica el dispositivo PnP del mismo contenedor, no el endpoint
    const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    const string ContainerKey = "System.Devices.Aep.ContainerId";

    static async Task<int?> BatteryAsync(string aepId)
    {
        try
        {
            var aep = await DeviceInformation.CreateFromIdAsync(aepId, new[] { ContainerKey }, DeviceInformationKind.AssociationEndpoint);
            if (!aep.Properties.TryGetValue(ContainerKey, out var c) || c is not Guid container) return null;

            var devices = await DeviceInformation.FindAllAsync(
                $"System.Devices.ContainerId:=\"{{{container}}}\"", new[] { BatteryKey }, DeviceInformationKind.Device);
            foreach (var d in devices)
            {
                if (d.Properties.TryGetValue(BatteryKey, out var v) && v is byte or int or uint or ushort)
                {
                    var pct = System.Convert.ToInt32(v);
                    if (pct is > 0 and <= 100) return pct;
                }
            }
        }
        catch { }
        return null;
    }
}
