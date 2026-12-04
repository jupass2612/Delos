using System.Net.Http.Json;
using System.Text.Json;

namespace Delos.Client;

// boton de una actividad
public sealed record DelosAction(string Id, string Label);

public sealed class DelosActivity
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public double? Progress { get; set; }
    public string? Glyph { get; set; }
    public string? Source { get; set; }

    // meeting, overdue, progress o info (define la prioridad en la isla)
    public string? Kind { get; set; }
    public List<DelosAction>? Actions { get; set; }
    public int? Ttl { get; set; }
}

public sealed class DelosActionEventArgs : EventArgs
{
    public required string ActivityId { get; init; }
    public required string ActionId { get; init; }
    public string? Label { get; init; }
}

// habla con Delos por localhost; si Delos no esta abierto no truena, solo regresa false
public sealed class DelosClient : IDisposable
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    readonly HttpClient _http;
    readonly string _source;
    readonly CancellationTokenSource _cts = new();
    Task? _listener;

    // source: nombre de tu app, ej. "cronos"; solo recibes los botones de tus actividades
    public DelosClient(string source, int port = 4510)
    {
        _source = source;
        _http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/"), Timeout = Timeout.InfiniteTimeSpan };
    }

    // ojo: llega en un hilo de fondo; en WPF usa Dispatcher para tocar la UI
    public event EventHandler<DelosActionEventArgs>? ActionInvoked;

    public async Task<bool> IsRunningAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            return (await _http.GetAsync("health", cts.Token)).IsSuccessStatusCode;
        }
        catch { return false; }
    }

    // crea o actualiza (mismo Id = actualiza)
    public async Task<bool> PushAsync(DelosActivity activity, CancellationToken ct = default)
    {
        activity.Source ??= _source;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var res = await _http.PostAsJsonAsync("activities", activity, Json, cts.Token);
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<bool> RemoveAsync(string id, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var res = await _http.DeleteAsync($"activities/{Uri.EscapeDataString(id)}", cts.Token);
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    // escucha los botones; si Delos se cierra reintenta cada 5 s
    public void StartListening()
    {
        _listener ??= Task.Run(ListenLoopAsync);
    }

    async Task ListenLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var stream = await _http.GetStreamAsync("events", _cts.Token);
                using var reader = new StreamReader(stream);
                string? evt = null;
                while (!_cts.IsCancellationRequested && await reader.ReadLineAsync(_cts.Token) is { } line)
                {
                    if (line.StartsWith("event: ")) evt = line[7..];
                    else if (line.StartsWith("data: ") && evt == "action") Raise(line[6..]);
                    else if (line.Length == 0) evt = null;
                }
            }
            catch when (!_cts.IsCancellationRequested) { }

            try { await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token); }
            catch { }
        }
    }

    void Raise(string json)
    {
        try
        {
            var data = JsonSerializer.Deserialize<ActionEvent>(json, Json);
            if (data is null || !string.Equals(data.Source, _source, StringComparison.OrdinalIgnoreCase)) return;
            ActionInvoked?.Invoke(this, new DelosActionEventArgs { ActivityId = data.ActivityId, ActionId = data.ActionId, Label = data.Label });
        }
        catch { /* evento raro, se ignora */ }
    }

    sealed record ActionEvent(string ActivityId, string ActionId, string? Label, string? Source);

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }
}
