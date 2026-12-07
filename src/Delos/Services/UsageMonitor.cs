using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Delos.Services;

// cuanto gasta Delos: CPU y memoria propios, cada 30 s
// se guarda un resumen por dia en uso.json para revisarlo despues de un dia de uso
public static class UsageMonitor
{
    static readonly DispatcherTimer Timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    static readonly DateTime Started = DateTime.Now;
    static TimeSpan _lastCpu;
    static DateTime _lastAt;
    static double _cpuSum;
    static int _samples;
    static DateTime _lastSave;

    public static double AvgCpu => _samples == 0 ? 0 : _cpuSum / _samples;
    public static double MaxCpu { get; private set; }
    public static double MemoryMb { get; private set; }
    public static double MaxMemoryMb { get; private set; }
    public static TimeSpan Uptime => DateTime.Now - Started;

    // desde que Windows abrio el proceso: cuando se vio la isla y cuando todo quedo prendido
    public static double? IslandMs { get; private set; }
    public static double? ReadyMs { get; private set; }

    static double SinceProcessStart()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return (DateTime.Now - p.StartTime).TotalMilliseconds;
        }
        catch { return 0; }
    }

    public static void MarkIsland() => IslandMs ??= SinceProcessStart();

    public static void MarkReady()
    {
        ReadyMs ??= SinceProcessStart();
        LogStartup();
        // el arranque deja mucha basura (WMI, WinRT, iconos); se limpia una vez para bajar la memoria
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    // un renglon por arranque (los ultimos 20) en arranque.log
    static void LogStartup()
    {
        try
        {
            var path = Path.Combine(AppPaths.DataDir, "arranque.log");
            var boot = TimeSpan.FromMilliseconds(Environment.TickCount64);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm} · isla {IslandMs / 1000:0.0} s · todo {ReadyMs / 1000:0.0} s" +
                       (boot < TimeSpan.FromMinutes(5) ? " · al iniciar Windows" : "");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            lines.Add(line);
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllLines(path, lines.TakeLast(20));
        }
        catch { }
    }

    public static string StartupSummary => IslandMs is null ? ""
        : $"Arranque: la isla apareció en {IslandMs / 1000:0.0} s" + (ReadyMs is { } r ? $" · todo listo en {r / 1000:0.0} s" : "");

    static string LogPath => Path.Combine(AppPaths.DataDir, "uso.json");

    public static void Start()
    {
        using var p = Process.GetCurrentProcess();
        _lastCpu = p.TotalProcessorTime;
        _lastAt = DateTime.UtcNow;
        _lastSave = DateTime.Now;
        Timer.Tick += (_, _) => Sample();
        Timer.Start();
    }

    static void Sample()
    {
        using var p = Process.GetCurrentProcess();
        var cpu = p.TotalProcessorTime;
        var now = DateTime.UtcNow;
        // porcentaje de toda la PC (como el Administrador de tareas)
        var pct = (cpu - _lastCpu).TotalMilliseconds / ((now - _lastAt).TotalMilliseconds * Environment.ProcessorCount) * 100;
        _lastCpu = cpu;
        _lastAt = now;

        _cpuSum += pct;
        _samples++;
        MaxCpu = Math.Max(MaxCpu, pct);
        MemoryMb = p.PrivateMemorySize64 / 1024d / 1024d;
        MaxMemoryMb = Math.Max(MaxMemoryMb, MemoryMb);

        if (DateTime.Now - _lastSave > TimeSpan.FromMinutes(10)) Save();
    }

    public record Day(string Date, double Hours, double AvgCpu, double MaxCpu, double MaxMemoryMb);

    // un renglon por dia; se queda la ultima semana
    public static void Save()
    {
        _lastSave = DateTime.Now;
        try
        {
            var days = Read();
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            days.RemoveAll(d => d.Date == today);
            days.Add(new Day(today, Math.Round(Uptime.TotalHours, 1), Math.Round(AvgCpu, 2), Math.Round(MaxCpu, 1), Math.Round(MaxMemoryMb)));
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(LogPath, JsonSerializer.Serialize(days.TakeLast(7), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    static List<Day> Read()
    {
        try { return File.Exists(LogPath) ? JsonSerializer.Deserialize<List<Day>>(File.ReadAllText(LogPath)) ?? new() : new(); }
        catch { return new(); }
    }

    public static string Summary =>
        _samples == 0 ? "Midiendo… (el primer dato sale a los 30 s)"
        : $"CPU {AvgCpu:0.0} % en promedio (máx {MaxCpu:0} %) · memoria {MemoryMb:0} MB (máx {MaxMemoryMb:0} MB) · {Uptime.TotalHours:0.0} h encendida";
}
