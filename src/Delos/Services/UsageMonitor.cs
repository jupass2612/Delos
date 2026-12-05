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
