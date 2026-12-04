using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Delos.Services;

// CPU y RAM cada 2 s; la temperatura solo cuando se abre la isla porque WMI es lento
public static class SystemMonitor
{
    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(2) };
    static ulong _idle, _kernel, _user;
    static DateTime _lastTemp = DateTime.MinValue;
    static bool _readingTemp;

    public static double Cpu { get; private set; }
    public static double Ram { get; private set; }
    public static double? Temperature { get; private set; }

    // cada muestra (en el hilo de UI)
    public static event Action? Sampled;

    public static void Start()
    {
        Timer.Tick += (_, _) => Sample();
        Sample();
        Timer.Start();
    }

    static void Sample()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong i = idle.Value, k = kernel.Value, u = user.Value;
            // kernel ya incluye el tiempo idle
            var total = (k - _kernel) + (u - _user);
            if (_kernel != 0 && total > 0) Cpu = Math.Clamp(100.0 * (total - (i - _idle)) / total, 0, 100);
            _idle = i; _kernel = k; _user = u;
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem)) Ram = mem.dwMemoryLoad;

        Sampled?.Invoke();
    }

    // la isla la pide al abrirse; si no hay sensor se queda en null
    public static void RefreshTemperature()
    {
        if (_readingTemp || DateTime.UtcNow - _lastTemp < TimeSpan.FromSeconds(10)) return;
        _readingTemp = true;
        var ui = Dispatcher.CurrentDispatcher;
        Task.Run(() =>
        {
            double? max = null;
            try
            {
                using var q = new ManagementObjectSearcher(@"root\cimv2",
                    "SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
                foreach (ManagementObject o in q.Get())
                {
                    // viene en kelvin (high precision en decimas)
                    var hp = Convert.ToDouble(o["HighPrecisionTemperature"] ?? 0);
                    var c = hp > 0 ? hp / 10 - 273.15 : Convert.ToDouble(o["Temperature"] ?? 0) - 273.15;
                    // zonas apagadas reportan 0 K o valores sin sentido
                    if (c is > 5 and < 125 && (max is null || c > max)) max = c;
                }
            }
            catch { }
            ui.BeginInvoke(() =>
            {
                Temperature = max;
                _lastTemp = DateTime.UtcNow;
                _readingTemp = false;
                Sampled?.Invoke();
            });
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FILETIME
    {
        public uint Low, High;
        public ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
