using System.Windows.Threading;
using Delos.Models;
using Delos.Services;
using Microsoft.Win32;

namespace Delos.Connectors;

// avisa cuando Windows Update necesita reiniciar
public sealed class WindowsUpdateConnector : Connector
{
    const string Id = "delos-reinicio";
    const string RebootKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(10) };
    DateTime _snoozedUntil;
    bool _shown;

    public WindowsUpdateConnector(ActivityStore store) : base(store) => _timer.Tick += (_, _) => Check();

    protected override void Start()
    {
        _timer.Start();
        Check();
    }

    protected override void Stop()
    {
        _timer.Stop();
        _shown = false;
        Store.Remove(Id);
    }

    static bool RebootPending()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(RebootKey);
            return k != null;
        }
        catch { return false; }
    }

    void Check()
    {
        if (!RebootPending())
        {
            // ya reiniciaste
            if (_shown) Store.Remove(Id);
            _shown = false;
            return;
        }
        if (_shown || DateTime.Now < _snoozedUntil) return;
        _shown = true;

        Store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = "Windows necesita reiniciar",
            Subtitle = "Para terminar de instalar actualizaciones",
            Glyph = "E777",
            Source = "delos.windowsupdate",
            Open = "ms-settings:windowsupdate",
            Kind = ActivityKinds.Info,
            Actions = new()
            {
                new() { Id = "later", Label = "En 4 horas" },
                new() { Id = "schedule", Label = "Elegir hora" },
            },
            Ttl = 0,
        }, action =>
        {
            // elegir hora abre la pagina de Windows donde se programa el reinicio
            if (action == "schedule") OpenShell("ms-settings:windowsupdate-restartoptions");
            _snoozedUntil = DateTime.Now.AddHours(4);
            _shown = false;
            Store.Remove(Id);
        });
    }
}
