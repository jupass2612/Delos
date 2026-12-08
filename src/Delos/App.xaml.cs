using System.IO;
using System.Windows;
using System.Windows.Threading;
using Delos.Dialogs;
using Delos.Services;
using Velopack;

namespace Delos;

public partial class App : Application
{
    Mutex? _mutex;
    ActivityServer? _server;
    TrayService? _tray;
    MiniIslandManager? _minis;
    Connectors.ConnectorManager? _connectors;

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
            e.Handled = true;

            // si el aviso mismo truena, no se encadenan avisos
            if (_crashShown) { Shutdown(); return; }
            _crashShown = true;

            if (DelosDialog.CrashError(e.Exception, AppPaths.CrashLog)) Restart();
            else Shutdown();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // en tareas sueltas solo se registra, no se cierra
            LogCrash("Task", e.Exception);
            e.SetObserved();
        };
    }

    bool _crashShown;

    // abre una instancia nueva y cierra esta
    public void Restart()
    {
        // si hay version nueva, reiniciar es buen momento para instalarla
        if (Updates?.HasPending == true)
        {
            ReleaseSingleInstance();
            Updates.ApplyNow();
            return;
        }
        ReleaseSingleInstance();
        try
        {
            if (Environment.ProcessPath is { } exe)
                System.Diagnostics.Process.Start(exe);
        }
        catch { }
        Shutdown();
    }

    void ReleaseSingleInstance()
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex = null;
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

        SettingsService.Load();
        Loc.Init();
        ThemeService.LoadSaved();
        ShelfService.Load();
        SystemMonitor.Start();
        UsageMonitor.Start();
        MemoryTrim.Start();

        var store = new ActivityStore(Dispatcher);
        var media = new MediaService();

        Updates = new UpdateService(store, Dispatcher);

        var timer = new TimerService(store);
        var island = new IslandWindow(media, store, Updates, timer);
        island.Show();
        // lo demas espera a que la isla ya se vea
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        try { _minis = new MiniIslandManager(island, store, media); }
        catch { /* sin mini islas no pasa nada */ }

        try { _tray = new TrayService(island.Menu, () => new System.Windows.Interop.WindowInteropHelper(island).Handle); }
        catch { /* sin bandeja la isla sigue igual */ }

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

        // conectores de Windows (descargas, bluetooth, micro/camara, juntas)
        try { _connectors = new Connectors.ConnectorManager(store); }
        catch { }

        try { await media.InitAsync(); }
        catch { /* sin acceso a medios, no pasa nada */ }

        Updates.Start();
        Updates.ShowWhatsNew();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _server?.Dispose();
        _tray?.Dispose();
        _minis?.Dispose();
        UsageMonitor.Save();
        // si quedo una version descargada, se instala al cerrar (sin volver a abrir)
        Updates?.ApplyOnExit();
        _connectors?.Dispose();
        ReleaseSingleInstance();
        base.OnExit(e);
    }
}
