using System.Windows;
using Delos.Services;
using Velopack;

namespace Delos;

public partial class App : Application
{
    Mutex? _mutex;
    ActivityServer? _server;

    public UpdateService? Updates { get; private set; }

    [STAThread]
    static void Main(string[] args)
    {
        // va primero: maneja instalacion, desinstalacion y aplica updates pendientes
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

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

        Updates = new UpdateService(store, Dispatcher);

        var island = new IslandWindow(media, store, Updates);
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

        Updates.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _server?.Dispose();
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}
