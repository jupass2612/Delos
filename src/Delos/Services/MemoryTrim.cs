using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Delos.Services;

// tras 5 min sin que la isla haga nada, se le regresa a Windows la memoria que no se usa
public static class MemoryTrim
{
    static readonly TimeSpan Quiet = TimeSpan.FromMinutes(5);
    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(1) };
    static DateTime _last = DateTime.UtcNow;
    static bool _done;

    public static void Start()
    {
        Timer.Tick += (_, _) => Check();
        Timer.Start();
    }

    // la isla avisa cada que se mueve algo
    public static void Touch()
    {
        _last = DateTime.UtcNow;
        _done = false;
    }

    static void Check()
    {
        if (_done || DateTime.UtcNow - _last < Quiet) return;
        _done = true;
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
        }
        catch { }
    }

    [DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
