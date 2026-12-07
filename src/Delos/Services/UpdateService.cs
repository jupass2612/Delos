using System.Reflection;
using System.Windows.Threading;
using Delos.Models;
using Velopack;
using Velopack.Sources;

namespace Delos.Services;

// actualizaciones con Velopack desde los releases de GitHub
// baja la nueva version en segundo plano y se instala sola: al cerrar Delos o de madrugada si no usas la PC
public sealed class UpdateService
{
    const string RepoUrl = "https://github.com/jupass2612/Delos";
    const string ActivityId = "delos-update";

    readonly UpdateManager _mgr = new(new GithubSource(RepoUrl, null, false));
    readonly ActivityStore _store;
    readonly DispatcherTimer _timer;
    // revisa cada 10 min si es buena hora para instalar
    readonly DispatcherTimer _nightTimer;
    UpdateInfo? _pending;
    bool _busy;

    public UpdateService(ActivityStore store, Dispatcher ui)
    {
        _store = store;
        _timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromHours(Settings.UpdateCheckHours) };
        _timer.Tick += (_, _) => _ = CheckAsync(silent: true);
        _nightTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMinutes(10) };
        _nightTimer.Tick += (_, _) => TryNightInstall();
    }

    // con dotnet run no esta instalada, ahi no hay updates
    public bool IsInstalled => _mgr.IsInstalled;
    public bool HasPending => _pending is not null;
    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();
    public event Action? StateChanged;

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    public string VersionText => IsInstalled ? $"v{_mgr.CurrentVersion}" : $"v{CurrentVersion} (dev)";

    public void Start()
    {
        if (!IsInstalled) return;
        // al iniciar Windows la red tarda; se espera medio minuto para no estorbar el arranque
        _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => _timer.Dispatcher.BeginInvoke(() => _ = CheckAsync(silent: true)));
        _timer.Start();
        _nightTimer.Start();
    }

    // silent: no avisa si no hay nada nuevo
    public async Task CheckAsync(bool silent)
    {
        if (!IsInstalled)
        {
            if (!silent) await Notify("Actualizaciones", "Solo funcionan en la versión instalada", ttl: 5);
            return;
        }
        if (_busy || _pending is not null) return;
        _busy = true;

        try
        {
            var info = await _mgr.CheckForUpdatesAsync();
            if (info is null)
            {
                if (!silent) await Notify("Delos está al día", VersionText, ttl: 4);
                return;
            }

            var v = info.TargetFullRelease.Version;
            // en automatico se baja callado; solo si la buscaste tu se ve el progreso
            if (!silent) await Notify($"Descargando v{v}", "Actualización de Delos", progress: 0);
            await _mgr.DownloadUpdatesAsync(info, p =>
            {
                if (!silent) _ = Notify($"Descargando v{v}", "Actualización de Delos", progress: p / 100.0);
            });

            _pending = info;
            await _store.RemoveAsync(ActivityId);
            // aviso corto (ya no se queda fijo): se instala sola
            await Notify($"Delos v{v} lista", "Se instala sola al cerrar Delos o esta noche", progress: null, ttl: 8);
        }
        catch (Exception ex)
        {
            if (!silent) await Notify("No se pudo actualizar", ex.Message, ttl: 8);
            else await _store.RemoveAsync(ActivityId);
        }
        finally
        {
            _busy = false;
            StateChanged?.Invoke();
        }
    }

    // aplica ya y reabre Delos
    public void ApplyNow()
    {
        if (_pending is null) return;
        _mgr.ApplyUpdatesAndRestart(_pending);
    }

    // al cerrar Delos: el instalador espera a que se cierre y actualiza sin abrirla
    public void ApplyOnExit()
    {
        if (_pending is null) return;
        try { _mgr.WaitExitThenApplyUpdates(_pending.TargetFullRelease, silent: true, restart: false); }
        catch { }
    }

    // de 2 a 5 de la mañana y 30 min sin tocar la PC: se instala y Delos se vuelve a abrir
    void TryNightInstall()
    {
        if (_pending is null) return;
        var hour = DateTime.Now.Hour;
        if (hour < 2 || hour >= 5 || IdleTime() < TimeSpan.FromMinutes(30)) return;
        try { _mgr.ApplyUpdatesAndRestart(_pending.TargetFullRelease); }
        catch { }
    }

    static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    // ---------- novedades ----------

    // despues de actualizar: un aviso con lo nuevo de esta version
    public void ShowWhatsNew()
    {
        if (!IsInstalled) return;
        var now = _mgr.CurrentVersion?.ToString();
        var last = SettingsService.Current.LastVersion;
        if (now is null || now == last) return;
        SettingsService.Update(s => s.LastVersion = now);
        // primera vez: ya sale la bienvenida
        if (last is null) return;

        var items = Changelog.For(now);
        _store.UpsertLocal(new ActivityRequest
        {
            Id = "delos-novedades",
            Title = $"Novedades de Delos v{now}",
            Subtitle = items.Count switch
            {
                0 => "Mejoras y correcciones",
                1 => items[0],
                _ => $"{items[0]} y {items.Count - 1} más",
            },
            Glyph = "E789",
            Source = "delos",
            Kind = ActivityKinds.Info,
            Open = $"{RepoUrl}/releases/tag/v{now}",
            Actions = new() { new() { Id = "more", Label = "Ver más" }, new() { Id = "ok", Label = "Listo" } },
            Ttl = 60,
        }, action =>
        {
            if (action == "more")
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"{RepoUrl}/releases/tag/v{now}") { UseShellExecute = true }); }
                catch { }
        });
    }

    Task Notify(string title, string subtitle, double? progress = null, int? ttl = null) =>
        _store.UpsertAsync(new ActivityRequest
        {
            Id = ActivityId,
            Title = Loc.T(title),
            Subtitle = Loc.T(subtitle),
            Progress = progress,
            Glyph = "E896", // icono de descarga
            Source = "Delos",
            Ttl = ttl,
        });
}
