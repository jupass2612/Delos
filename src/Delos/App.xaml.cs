using System.Windows;
using Delos.Services;

namespace Delos;

public partial class App : Application
{
    Mutex? _mutex;
    ActivityServer? _server;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // solo una isla a la vez
        _mutex = new Mutex(true, "Delos.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            _mutex = null;
            Shutdown();
            return;
        }

        ThemeService.LoadSaved();

        var store = new ActivityStore(Dispatcher);
        var media = new MediaService();

        var island = new IslandWindow(media, store);
        island.Show();

        try
        {
            _server = new ActivityServer(store, Settings.ApiPort);
            _server.Start();
        }
        catch
        {
            // si el puerto esta ocupado la isla sigue funcionando sin API
            _server = null;
        }

        try { await media.InitAsync(); }
        catch { /* sin acceso a medios, no pasa nada */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _server?.Dispose();
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}
