using System.Windows;
using Delos.Models;
using Delos.Services;
using Windows.System.Power;

namespace Delos.Connectors;

// cargador conectado / desconectado y batería baja
public sealed class BatteryConnector : Connector
{
    const string ChargerId = "delos-cargador";
    const string LowId = "delos-bateria";
    const int Low = 20;
    const int Critical = 10;

    PowerSupplyStatus _lastSupply;
    // para avisar una sola vez por descarga en cada umbral
    int _warnedAt = 101;

    public BatteryConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        // en una PC de escritorio no hay nada que avisar
        if (PowerManager.BatteryStatus == BatteryStatus.NotPresent) return;
        _lastSupply = PowerManager.PowerSupplyStatus;
        PowerManager.PowerSupplyStatusChanged += OnSupply;
        PowerManager.RemainingChargePercentChanged += OnPercent;
    }

    protected override void Stop()
    {
        PowerManager.PowerSupplyStatusChanged -= OnSupply;
        PowerManager.RemainingChargePercentChanged -= OnPercent;
        Store.Remove(ChargerId);
        Store.Remove(LowId);
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    void OnSupply(object? sender, object e) => Ui(() =>
    {
        var now = PowerManager.PowerSupplyStatus;
        var wasPlugged = _lastSupply != PowerSupplyStatus.NotPresent;
        var plugged = now != PowerSupplyStatus.NotPresent;
        _lastSupply = now;
        if (!Running || plugged == wasPlugged) return;

        var pct = PowerManager.RemainingChargePercent;
        if (plugged)
        {
            // al cargar ya no aplica el aviso de batería baja
            Store.Remove(LowId);
            _warnedAt = 101;
        }

        Store.UpsertLocal(new ActivityRequest
        {
            Id = ChargerId,
            Title = plugged ? "Cargando" : "Sin cargador",
            Subtitle = "",
            Progress = pct / 100.0,
            Glyph = plugged ? "EA93" : "E83F",
            Source = "delos.bateria",
            Open = "ms-settings:batterysaver",
            Kind = ActivityKinds.Osd,
            Ttl = 4,
        }, null);
    });

    void OnPercent(object? sender, object e) => Ui(() =>
    {
        if (!Running || PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent) return;
        var pct = PowerManager.RemainingChargePercent;
        var threshold = pct <= Critical ? Critical : pct <= Low ? Low : 0;
        if (threshold == 0 || threshold >= _warnedAt) return;
        _warnedAt = threshold;

        Store.UpsertLocal(new ActivityRequest
        {
            Id = LowId,
            Title = "Batería baja",
            Subtitle = $"{pct}% · conecta el cargador",
            Progress = pct / 100.0,
            Glyph = "E850",
            Source = "delos.bateria",
            Open = "ms-settings:batterysaver",
            Kind = ActivityKinds.Overdue,
            Actions = new() { new() { Id = "ok", Label = "Listo" } },
            Ttl = 0,
        }, _ => Store.Remove(LowId));
    });
}
