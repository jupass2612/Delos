using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;
using Windows.Networking.Connectivity;

namespace Delos.Connectors;

// avisa cuando cambia la red, se pierde internet o se conecta/desconecta la VPN
public sealed class NetworkConnector : Connector
{
    const string NetId = "delos-red";
    const string OfflineId = "delos-sin-internet";
    const string VpnId = "delos-vpn";

    // nombres comunes de clientes VPN en la descripción del adaptador
    static readonly string[] VpnHints =
    {
        "vpn", "anyconnect", "globalprotect", "pangp", "fortinet", "fortissl", "forticlient", "wireguard",
        "openvpn", "tap-windows", "juniper", "pulse", "zscaler", "checkpoint", "sonicwall", "netextender", "wintun",
    };

    // los cambios de red llegan en rafaga: se espera 2 s a que se calme
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(2) };
    Snapshot? _last;

    sealed record Snapshot(bool Online, string? Network, bool Wifi, string? Vpn);

    public NetworkConnector(ActivityStore store) : base(store)
    {
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Evaluate();
        };
    }

    protected override void Start()
    {
        _last = Read();
        NetworkChange.NetworkAddressChanged += OnChanged;
        NetworkChange.NetworkAvailabilityChanged += OnChanged;
    }

    protected override void Stop()
    {
        NetworkChange.NetworkAddressChanged -= OnChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnChanged;
        _debounce.Stop();
        Store.Remove(NetId);
        Store.Remove(OfflineId);
        Store.Remove(VpnId);
    }

    void OnChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() => { _debounce.Stop(); _debounce.Start(); });

    static Snapshot Read()
    {
        string? name = null;
        var online = false;
        var wifi = false;
        try
        {
            var profile = global::Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (profile != null)
            {
                online = profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
                name = profile.ProfileName;
                wifi = profile.IsWlanConnectionProfile;
            }
        }
        catch { }

        string? vpn = null;
        try
        {
            vpn = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Ppp ||
                            VpnHints.Any(h => n.Description.Contains(h, StringComparison.OrdinalIgnoreCase) ||
                                              n.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
                .Select(n => n.Name)
                .FirstOrDefault();
        }
        catch { }

        return new Snapshot(online, name, wifi, vpn);
    }

    void Evaluate()
    {
        if (!Running) return;
        var now = Read();
        var before = _last;
        _last = now;
        if (before is null) return;

        // internet
        if (!now.Online && before.Online)
        {
            Push(OfflineId, "Sin internet", now.Network ?? "Revisa el Wi-Fi o el cable", "E871", ActivityKinds.Overdue, 0);
        }
        else if (now.Online && (!before.Online || now.Network != before.Network))
        {
            Store.Remove(OfflineId);
            Push(NetId, now.Wifi ? "Wi-Fi conectado" : "Red conectada", now.Network ?? "", now.Wifi ? "E701" : "E839", ActivityKinds.Info, 4);
        }

        // vpn
        if (now.Vpn != null && before.Vpn == null)
            Push(VpnId, "VPN conectada", now.Vpn, "E72E", ActivityKinds.Info, 5);
        else if (now.Vpn == null && before.Vpn != null)
            Push(VpnId, "VPN desconectada", before.Vpn, "E785", ActivityKinds.Info, 6);
    }

    void Push(string id, string title, string subtitle, string glyph, string kind, int ttl) =>
        Store.UpsertLocal(new ActivityRequest
        {
            Id = id,
            Title = title,
            Subtitle = subtitle,
            Glyph = glyph,
            Source = "delos.red",
            Open = "ms-settings:network-status",
            Kind = kind,
            Ttl = ttl,
        }, null);
}
