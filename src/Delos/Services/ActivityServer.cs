using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Delos.Models;

namespace Delos.Services;

// API local para que cualquier app mande live activities
// solo escucha en localhost
public sealed class ActivityServer : IDisposable
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly HttpListener _listener = new();
    readonly ActivityStore _store;
    readonly CancellationTokenSource _cts = new();

    // apps escuchando /events
    readonly List<Channel<string>> _subscribers = new();

    public ActivityServer(ActivityStore store, int port)
    {
        _store = store;
        _listener.Prefixes.Add($"http://localhost:{port}/");

        // botones tocados en la isla -> a quien escuche /events
        _store.ActionInvoked += (item, action) => Publish("action", new
        {
            activityId = item.Id,
            actionId = action.Id,
            label = action.Label,
            source = item.Source,
        });
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    async Task HandleAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        try
        {
            // bloquea peticiones que vengan de un navegador
            if (!string.IsNullOrEmpty(req.Headers["Origin"]))
            {
                await WriteAsync(res, 403, new { error = "no se aceptan peticiones de navegador" });
                return;
            }

            var parts = req.Url!.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var root = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";

            switch (req.HttpMethod, root, parts.Length)
            {
                case ("GET", "health", 1):
                    await WriteAsync(res, 200, new { ok = true, app = "Delos", version = UpdateService.CurrentVersion });
                    break;

                case ("GET", "events", 1):
                    await StreamEventsAsync(res);
                    break;

                case ("GET", "activities", 1):
                    await WriteAsync(res, 200, await _store.SnapshotAsync());
                    break;

                case ("POST", "activities", 1):
                    await PostAsync(req, res);
                    break;

                case ("GET", "theme", 1):
                    await WriteAsync(res, 200, new { theme = ThemeService.Current.Key, available = ThemeService.All.Select(t => t.Key) });
                    break;

                case ("POST", "theme", 1):
                    await PostThemeAsync(req, res);
                    break;

                case ("DELETE", "activities", 1):
                    await _store.ClearAsync();
                    res.StatusCode = 204;
                    break;

                case ("DELETE", "activities", 2):
                    var removed = await _store.RemoveAsync(Uri.UnescapeDataString(parts[1]));
                    if (removed) res.StatusCode = 204;
                    else await WriteAsync(res, 404, new { error = "no existe esa actividad" });
                    break;

                default:
                    await WriteAsync(res, 404, new { error = "ruta no encontrada" });
                    break;
            }
        }
        catch (JsonException)
        {
            await WriteAsync(res, 400, new { error = "json invalido" });
        }
        catch (Exception ex)
        {
            await WriteAsync(res, 500, new { error = ex.Message });
        }
        finally
        {
            res.Close();
        }
    }

    async Task PostAsync(HttpListenerRequest req, HttpListenerResponse res)
    {
        // exigir json evita que un sitio web lo mande como form
        if (req.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
        {
            await WriteAsync(res, 415, new { error = "Content-Type debe ser application/json" });
            return;
        }

        var body = await JsonSerializer.DeserializeAsync<ActivityRequest>(req.InputStream, Json);
        if (body is null)
        {
            await WriteAsync(res, 400, new { error = "body vacio" });
            return;
        }

        // por la API solo se abren enlaces, nunca programas ni archivos
        body.Open = SafeOpen(body.Open);

        var id = await _store.UpsertAsync(body);
        if (id is null) await WriteAsync(res, 400, new { error = "una actividad nueva necesita title" });
        else await WriteAsync(res, 200, new { id });
    }

    static readonly string[] OpenSchemes = { "http", "https", "mailto", "msteams", "ms-settings", "ms-outlook", "outlookcal" };

    static string? SafeOpen(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return target;
        return Uri.TryCreate(target.Trim(), UriKind.Absolute, out var u) && !u.IsFile
               && OpenSchemes.Contains(u.Scheme, StringComparer.OrdinalIgnoreCase)
            ? u.OriginalString
            : null;
    }

    async Task PostThemeAsync(HttpListenerRequest req, HttpListenerResponse res)
    {
        if (req.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
        {
            await WriteAsync(res, 415, new { error = "Content-Type debe ser application/json" });
            return;
        }

        using var doc = await JsonDocument.ParseAsync(req.InputStream);
        var key = doc.RootElement.TryGetProperty("theme", out var v) ? v.GetString() : null;
        var theme = ThemeService.Find(key);
        if (theme is null)
        {
            await WriteAsync(res, 400, new { error = "tema no existe", available = ThemeService.All.Select(t => t.Key) });
            return;
        }

        // los recursos de WPF solo se tocan en el hilo de UI
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => ThemeService.Apply(theme));
        await WriteAsync(res, 200, new { theme = theme.Key });
    }

    // server-sent events: la conexion queda abierta y se manda un evento por boton
    async Task StreamEventsAsync(HttpListenerResponse res)
    {
        res.StatusCode = 200;
        res.ContentType = "text/event-stream; charset=utf-8";
        res.SendChunked = true;
        res.Headers["Cache-Control"] = "no-cache";

        var channel = Channel.CreateUnbounded<string>();
        lock (_subscribers) _subscribers.Add(channel);
        try
        {
            await WriteRawAsync(res, ": conectado a Delos\n\n");
            while (!_cts.IsCancellationRequested)
            {
                string msg;
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                wait.CancelAfter(TimeSpan.FromSeconds(20));
                try { msg = await channel.Reader.ReadAsync(wait.Token); }
                catch (OperationCanceledException) when (!_cts.IsCancellationRequested)
                {
                    // keep-alive para detectar si la app se fue
                    msg = ": ping\n\n";
                }
                await WriteRawAsync(res, msg);
            }
        }
        catch { /* la app cerro la conexion */ }
        finally
        {
            lock (_subscribers) _subscribers.Remove(channel);
        }
    }

    public void Publish(string evt, object data)
    {
        var msg = $"event: {evt}\ndata: {JsonSerializer.Serialize(data, Json)}\n\n";
        lock (_subscribers)
            foreach (var ch in _subscribers) ch.Writer.TryWrite(msg);
    }

    static async Task WriteRawAsync(HttpListenerResponse res, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await res.OutputStream.WriteAsync(bytes);
        await res.OutputStream.FlushAsync();
    }

    static async Task WriteAsync(HttpListenerResponse res, int status, object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json));
        res.StatusCode = status;
        res.ContentType = "application/json; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); _listener.Close(); } catch { }
    }
}
