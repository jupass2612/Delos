using System.Diagnostics;
using System.Windows;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// avisa si el CPU o la RAM se quedan casi al 100 % y dice que app es
public sealed class PerformanceConnector : Connector
{
    const string CpuId = "delos-cpu";
    const string RamId = "delos-ram";

    // 15 muestras de 2 s = 30 s seguidos
    const int SamplesToAlert = 15;
    const double High = 95;
    const double Calm = 80;

    readonly Watch _cpu = new(CpuId);
    readonly Watch _ram = new(RamId);

    sealed class Watch
    {
        public Watch(string id) => Id = id;
        public string Id { get; }
        public int HighCount;
        public int CalmCount;
        public bool Shown;
        public bool Busy;
        public DateTime MutedUntil;
    }

    public PerformanceConnector(ActivityStore store) : base(store) { }

    protected override void Start() => SystemMonitor.Sampled += OnSample;

    protected override void Stop()
    {
        SystemMonitor.Sampled -= OnSample;
        foreach (var w in new[] { _cpu, _ram })
        {
            w.HighCount = w.CalmCount = 0;
            w.Shown = false;
        }
        Store.Remove(CpuId);
        Store.Remove(RamId);
    }

    void OnSample()
    {
        Check(_cpu, SystemMonitor.Cpu, "CPU", TopCpuAsync);
        Check(_ram, SystemMonitor.Ram, "Memoria", TopRamAsync);
    }

    void Check(Watch w, double value, string what, Func<Task<string?>> top)
    {
        if (value >= High) { w.HighCount++; w.CalmCount = 0; }
        else if (value < Calm) { w.CalmCount++; w.HighCount = 0; }
        else w.HighCount = 0;

        // ya se calmo: se quita el aviso
        if (w.Shown && w.CalmCount >= 5)
        {
            w.Shown = false;
            Store.Remove(w.Id);
        }

        if (w.Shown || w.Busy || w.HighCount < SamplesToAlert || DateTime.UtcNow < w.MutedUntil) return;

        w.Busy = true;
        _ = Task.Run(top).ContinueWith(t => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            w.Busy = false;
            if (!Running) return;
            w.Shown = true;
            var app = t.IsCompletedSuccessfully ? t.Result : null;
            Store.UpsertLocal(new ActivityRequest
            {
                Id = w.Id,
                Title = $"{what} al {value:0} %",
                Subtitle = app is null ? "Lleva más de 30 s así" : $"{app} es la que más usa",
                Progress = value / 100,
                Glyph = "E9D9",
                Source = "delos.rendimiento",
            Open = "taskmgr.exe",
                Kind = ActivityKinds.Overdue,
                Actions = new()
                {
                    new() { Id = "taskmgr", Label = "Ver procesos" },
                    new() { Id = "mute", Label = "Ignorar" },
                },
                Ttl = 0,
            }, action =>
            {
                if (action == "taskmgr") OpenShell("taskmgr.exe");
                // no vuelve a avisar en 15 min
                w.MutedUntil = DateTime.UtcNow.AddMinutes(15);
                w.Shown = false;
                Store.Remove(w.Id);
            });
        }));
    }

    // dos fotos del tiempo de CPU de cada proceso con 1 s de diferencia
    static async Task<string?> TopCpuAsync()
    {
        var before = Snapshot(p => p.TotalProcessorTime.TotalMilliseconds);
        await Task.Delay(1000);
        var after = Snapshot(p => p.TotalProcessorTime.TotalMilliseconds);
        var top = after.Where(a => before.ContainsKey(a.Key))
            .OrderByDescending(a => a.Value.Value - before[a.Key].Value)
            .Select(a => (int?)a.Key)
            .FirstOrDefault();
        return top is { } pid ? FriendlyName(pid, after[pid].Name) : null;
    }

    static Task<string?> TopRamAsync()
    {
        // se suman los procesos con el mismo nombre (Chrome tiene muchos)
        var top = Snapshot(p => p.WorkingSet64)
            .GroupBy(v => v.Value.Name)
            .OrderByDescending(g => g.Sum(v => v.Value.Value))
            .FirstOrDefault();
        if (top is null) return Task.FromResult<string?>(null);
        var biggest = top.OrderByDescending(v => v.Value.Value).First();
        return Task.FromResult<string?>(FriendlyName(biggest.Key, top.Key));
    }

    static Dictionary<int, (string Name, double Value)> Snapshot(Func<Process, double> read)
    {
        var result = new Dictionary<int, (string, double)>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id is 0 or 4) continue;
                result[p.Id] = (p.ProcessName, read(p));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return result;
    }

    // "Google Chrome" en lugar de "chrome"; solo del ganador porque es lento
    static string FriendlyName(int pid, string fallback)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var desc = p.MainModule?.FileVersionInfo.FileDescription;
            if (!string.IsNullOrWhiteSpace(desc)) return desc.Trim();
        }
        catch { }
        return fallback;
    }
}
