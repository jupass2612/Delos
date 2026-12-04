using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// builds y releases de GitHub Actions: progreso mientras corren, aviso al terminar
public sealed class GitHubConnector : Connector
{
    static readonly HttpClient Http = CreateClient();

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(45) };
    // GitHub no cobra las respuestas 304, asi se puede preguntar seguido sin token
    readonly Dictionary<string, string> _etags = new();
    readonly Dictionary<string, JsonElement[]> _lastRuns = new();
    // runs que vimos corriendo; solo esos avisan al terminar
    readonly HashSet<long> _watching = new();
    readonly HashSet<long> _announced = new();
    DateTime _started;
    bool _busy;

    public static string? LastError { get; private set; }

    public GitHubConnector(ActivityStore store) : base(store) => _timer.Tick += async (_, _) => await PollAsync();

    string? _repos;

    protected override void Start()
    {
        _started = DateTime.UtcNow;
        _repos = SettingsService.Current.GitHubRepos;
        SettingsService.Changed += OnSettings;
        _timer.Start();
        _ = PollAsync();
    }

    // repos nuevos: se revisa de una vez
    void OnSettings()
    {
        if (SettingsService.Current.GitHubRepos == _repos) return;
        _repos = SettingsService.Current.GitHubRepos;
        _ = PollAsync();
    }

    protected override void Stop()
    {
        SettingsService.Changed -= OnSettings;
        _timer.Stop();
        foreach (var id in _watching) Store.Remove(IdFor(id));
        _watching.Clear();
        _etags.Clear();
        _lastRuns.Clear();
    }

    static HttpClient CreateClient()
    {
        var c = new HttpClient { BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Delos");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    static string IdFor(long runId) => $"gh-{runId}";

    async Task PollAsync()
    {
        var repos = ServersConnector.Parse(SettingsService.Current.GitHubRepos).Where(r => r.Contains('/')).ToArray();
        if (_busy || repos.Length == 0) return;
        _busy = true;
        try
        {
            var token = SettingsService.GitHubToken;
            foreach (var repo in repos)
            {
                var runs = await RunsAsync(repo, token);
                if (!Running) return;
                foreach (var run in runs) await ApplyAsync(repo, run, token);
            }
        }
        finally { _busy = false; }
    }

    async Task<JsonElement[]> RunsAsync(string repo, string? token)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"repos/{repo}/actions/runs?per_page=5");
            if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (_etags.TryGetValue(repo, out var etag)) req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(etag));

            using var res = await Http.SendAsync(req);
            // sin cambios: lo mismo de la vez pasada (para seguir el progreso)
            if (res.StatusCode == HttpStatusCode.NotModified) return _lastRuns.GetValueOrDefault(repo) ?? Array.Empty<JsonElement>();
            if (!res.IsSuccessStatusCode)
            {
                LastError = res.StatusCode == HttpStatusCode.NotFound
                    ? $"No encontré {repo} (si es privado necesita token)"
                    : $"GitHub respondió {(int)res.StatusCode}";
                return Array.Empty<JsonElement>();
            }

            if (res.Headers.ETag is { } e) _etags[repo] = e.ToString();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var runs = doc.RootElement.GetProperty("workflow_runs").EnumerateArray().Select(r => r.Clone()).ToArray();
            _lastRuns[repo] = runs;
            LastError = null;
            return runs;
        }
        catch
        {
            return Array.Empty<JsonElement>();
        }
    }

    async Task ApplyAsync(string repo, JsonElement run, string? token)
    {
        var id = run.GetProperty("id").GetInt64();
        var status = run.GetProperty("status").GetString();
        var conclusion = run.TryGetProperty("conclusion", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        var name = run.GetProperty("name").GetString() ?? "Workflow";
        var url = run.GetProperty("html_url").GetString();
        var repoName = repo[(repo.IndexOf('/') + 1)..];
        var started = run.TryGetProperty("run_started_at", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetDateTime() : DateTime.UtcNow;
        var title = $"{repoName} · {name}";

        if (status != "completed")
        {
            // solo los que arrancaron con Delos abierto (no los viejos que se quedaron colgados)
            if (started < _started.AddMinutes(-30)) return;
            _watching.Add(id);
            var (done, total) = token != null ? await StepsAsync(repo, id, token) : (0, 0);
            var mins = Math.Max(0, (int)(DateTime.UtcNow - started).TotalMinutes);
            Store.UpsertLocal(new ActivityRequest
            {
                Id = IdFor(id),
                Title = title,
                Subtitle = status == "queued" ? "En cola" : total > 0 ? $"Paso {done} de {total} · {mins} min" : $"Corriendo · {mins} min",
                Progress = total > 0 ? (double)done / total : null,
                Glyph = "E895",
                Source = "delos.github",
                Open = url,
                Kind = ActivityKinds.Progress,
                Ttl = 0,
            }, null);
            return;
        }

        if (!_watching.Remove(id) || !_announced.Add(id)) return;

        var ok = conclusion == "success";
        Store.UpsertLocal(new ActivityRequest
        {
            Id = IdFor(id),
            Title = title,
            Subtitle = ok ? "Terminó bien" : conclusion == "cancelled" ? "Se canceló" : "Falló",
            Progress = ok ? 1 : null,
            Glyph = ok ? "E73E" : "E783",
            Source = "delos.github",
                Open = url,
            Kind = ok ? ActivityKinds.Info : ActivityKinds.Overdue,
            Actions = new() { new() { Id = "open", Label = "Ver en GitHub" } },
            Ttl = ok ? 8 : 0,
        }, _ =>
        {
            if (url != null) OpenShell(url);
            Store.Remove(IdFor(id));
        });
    }

    // pasos terminados / total del job que esta corriendo
    static async Task<(int, int)> StepsAsync(string repo, long runId, string token)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"repos/{repo}/actions/runs/{runId}/jobs");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return (0, 0);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            int done = 0, total = 0;
            foreach (var job in doc.RootElement.GetProperty("jobs").EnumerateArray())
            {
                if (!job.TryGetProperty("steps", out var steps)) continue;
                foreach (var step in steps.EnumerateArray())
                {
                    total++;
                    if (step.GetProperty("status").GetString() == "completed") done++;
                }
            }
            return (done, total);
        }
        catch { return (0, 0); }
    }
}
