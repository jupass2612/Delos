using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// revisa cada 30 s los servidores de Ajustes y avisa si se caen o vuelven
// "host" usa ping; "host:22" prueba ese puerto (para los que bloquean el ping)
public sealed class ServersConnector : Connector
{
    // dos fallas seguidas para no avisar por un ping perdido
    const int FailsToAlert = 2;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly Dictionary<string, State> _hosts = new(StringComparer.OrdinalIgnoreCase);
    bool _checking;

    sealed class State
    {
        public int Fails;
        public bool Down;
        public bool Dismissed;
        public DateTime DownSince;
    }

    public ServersConnector(ActivityStore store) : base(store) => _timer.Tick += async (_, _) => await CheckAsync();

    protected override void Start()
    {
        SettingsService.Changed += OnSettings;
        OnSettings();
        _timer.Start();
        _ = CheckAsync();
    }

    protected override void Stop()
    {
        SettingsService.Changed -= OnSettings;
        _timer.Stop();
        foreach (var h in _hosts.Keys) Store.Remove(IdFor(h));
        _hosts.Clear();
    }

    public static string[] Parse(string? text) =>
        (text ?? "").Split(new[] { ',', ';', '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // agrega los nuevos y quita los que borraste
    void OnSettings()
    {
        var list = Parse(SettingsService.Current.Servers);
        foreach (var gone in _hosts.Keys.Except(list, StringComparer.OrdinalIgnoreCase).ToList())
        {
            _hosts.Remove(gone);
            Store.Remove(IdFor(gone));
        }
        foreach (var h in list) _hosts.TryAdd(h, new State());
    }

    static string IdFor(string host) => "srv-" + host.ToLowerInvariant();

    async Task CheckAsync()
    {
        if (_checking || _hosts.Count == 0) return;
        _checking = true;
        try
        {
            var hosts = _hosts.Keys.ToArray();
            var results = await Task.WhenAll(hosts.Select(IsUpAsync));
            if (!Running) return;
            for (var i = 0; i < hosts.Length; i++)
                if (_hosts.TryGetValue(hosts[i], out var st)) Apply(hosts[i], st, results[i]);
        }
        finally { _checking = false; }
    }

    void Apply(string host, State st, bool up)
    {
        if (up)
        {
            st.Fails = 0;
            if (!st.Down) return;
            st.Down = false;
            st.Dismissed = false;
            var mins = (int)(DateTime.Now - st.DownSince).TotalMinutes;
            Store.UpsertLocal(new ActivityRequest
            {
                Id = IdFor(host),
                Title = $"{host} volvió",
                Subtitle = mins < 1 ? "Estuvo caído menos de un minuto" : $"Estuvo caído {mins} min",
                Glyph = "E968",
                Source = "delos.servidores",
                Kind = ActivityKinds.Info,
                Actions = new(),
                Ttl = 8,
            }, null);
            return;
        }

        st.Fails++;
        if (st.Down || st.Fails < FailsToAlert) return;
        st.Down = true;
        st.DownSince = DateTime.Now.AddSeconds(-30 * (FailsToAlert - 1));
        if (st.Dismissed) return;

        Store.UpsertLocal(new ActivityRequest
        {
            Id = IdFor(host),
            Title = $"{host} no responde",
            Subtitle = $"Desde las {st.DownSince:HH:mm}",
            Glyph = "E968",
            Source = "delos.servidores",
            Kind = ActivityKinds.Overdue,
            Actions = new() { new() { Id = "ok", Label = "Enterado" } },
            Ttl = 0,
        }, _ =>
        {
            // se quita hasta que vuelva; al volver si avisa
            st.Dismissed = true;
            Store.Remove(IdFor(host));
        });
    }

    static async Task<bool> IsUpAsync(string entry)
    {
        try
        {
            var colon = entry.LastIndexOf(':');
            if (colon > 0 && int.TryParse(entry[(colon + 1)..], out var port))
            {
                using var tcp = new TcpClient();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await tcp.ConnectAsync(entry[..colon], port, cts.Token);
                return true;
            }

            using var ping = new Ping();
            var reply = await ping.SendPingAsync(entry, 2000);
            return reply.Status == IPStatus.Success;
        }
        catch { return false; }
    }
}
