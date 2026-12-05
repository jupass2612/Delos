using System.Reflection;
using System.Windows.Threading;
using Delos.Models;
using Velopack;
using Velopack.Sources;

namespace Delos.Services;

// actualizaciones con Velopack desde los releases de GitHub
// baja la nueva version en segundo plano; se aplica al reiniciar
public sealed class UpdateService
{
    const string RepoUrl = "https://github.com/jupass2612/Delos";
    const string ActivityId = "delos-update";

    readonly UpdateManager _mgr = new(new GithubSource(RepoUrl, null, false));
    readonly ActivityStore _store;
    readonly DispatcherTimer _timer;
    UpdateInfo? _pending;
    bool _busy;

    public UpdateService(ActivityStore store, Dispatcher ui)
    {
        _store = store;
        _timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromHours(Settings.UpdateCheckHours) };
        _timer.Tick += (_, _) => _ = CheckAsync(silent: true);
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
            await Notify($"Descargando v{v}", "Actualización de Delos", progress: 0);

            await _mgr.DownloadUpdatesAsync(info, p => _ = Notify($"Descargando v{v}", "Actualización de Delos", progress: p / 100.0));

            _pending = info;
            // se quita la de descarga para que no quede la barra al 100%
            await _store.RemoveAsync(ActivityId);
            await Notify($"Delos v{v} lista", "Se instala al reiniciar · clic derecho → Actualizar", progress: null, ttl: 0);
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

    Task Notify(string title, string subtitle, double? progress = null, int? ttl = null) =>
        _store.UpsertAsync(new ActivityRequest
        {
            Id = ActivityId,
            Title = title,
            Subtitle = subtitle,
            Progress = progress,
            Glyph = "E896", // icono de descarga
            Source = "Delos",
            Ttl = ttl,
        });
}
