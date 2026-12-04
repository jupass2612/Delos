using System.IO;
using System.Windows;
using System.Windows.Threading;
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
        app.HookCrashLog();
        app.Run();
    }

    // cualquier error no controlado queda en %APPDATA%\Delos\crash.log
    void HookCrashLog()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            LogCrash("UI", e.Exception);
            MessageBox.Show($"Delos tuvo un error y se va a cerrar.\n\n{e.Exception.Message}\n\nDetalle en:\n{AppPaths.CrashLog}",
                "Delos", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // en tareas sueltas solo se registra, no se cierra
            LogCrash("Task", e.Exception);
            e.SetObserved();
        };
    }

    static void LogCrash(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.AppendAllText(AppPaths.CrashLog,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{UpdateService.CurrentVersion} ({source})\n{ex}\n\n");
        }
        catch { }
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
