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

        Store.UpsertLocal(new ActivityRequest
        {
            Id = $"bt-{u.Id.GetHashCode():X}",
            Title = dev.Name,
            Subtitle = now ? "Conectado" : "Se desconectó",
            Glyph = "E702",
            Source = "delos.bluetooth",
            Kind = ActivityKinds.Info,
            Ttl = 5,
        }, null);
    }
}
