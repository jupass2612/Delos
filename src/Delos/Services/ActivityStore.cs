using System.Collections.ObjectModel;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// guarda las live activities, todo corre en el hilo de UI
public sealed class ActivityStore
{
    readonly Dispatcher _ui;
    readonly Dictionary<string, DispatcherTimer> _timers = new();

    // ordenadas: mas prioridad primero, y entre iguales la mas reciente
    public ObservableCollection<LiveActivity> Items { get; } = new();
    public event Action? Changed;

    // alguien toco un boton de una actividad que no es de Delos
    public event Action<LiveActivity, ActivityAction>? ActionInvoked;

    public ActivityStore(Dispatcher ui) => _ui = ui;

    public LiveActivity? Top => Items.Count > 0 ? Items[0] : null;

    public Task<string?> UpsertAsync(ActivityRequest r) => _ui.InvokeAsync(() => Upsert(r)).Task;
    public Task<bool> RemoveAsync(string id) => _ui.InvokeAsync(() => Remove(id)).Task;
    public Task ClearAsync() => _ui.InvokeAsync(Clear).Task;
    // lo privado (la contraseña que enseñas con "Ver") no sale por la API
    public Task<List<ActivityDto>> SnapshotAsync() =>
        _ui.InvokeAsync(() => Items.Where(a => a.Source != "delos.contrasena").Select(ActivityDto.From).ToList()).Task;

    // para los conectores internos (ya en el hilo de UI); sus botones los atiende local
    public string? UpsertLocal(ActivityRequest r, Action<string>? local)
    {
        r.Title = Loc.Tn(r.Title);
        r.Subtitle = Loc.Tn(r.Subtitle);
        if (r.Actions != null) foreach (var x in r.Actions) x.Label = Loc.T(x.Label);
        var id = Upsert(r);
        if (id is not null && Items.FirstOrDefault(a => a.Id == id) is { } item) item.LocalHandler = local;
        return id;
    }

    public bool Contains(string id) => Items.Any(a => a.Id == id);

    // regresa null si es nueva y no trae titulo
    public string? Upsert(ActivityRequest r)
    {
        var id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N")[..8] : r.Id.Trim();
        var item = Items.FirstOrDefault(a => a.Id == id);

        // la misma junta puede llegar de Cronos y del conector de Delos: se juntan en una
        if (item is null && string.Equals(r.Kind, ActivityKinds.Meeting, StringComparison.OrdinalIgnoreCase)
            && Items.FirstOrDefault(a => a.Kind == ActivityKinds.Meeting && string.Equals(a.Title, r.Title, StringComparison.OrdinalIgnoreCase)) is { } twin)
        {
            item = twin;
            id = twin.Id;
            // no pierde el boton Unirme si el que llega no lo trae
            if (r.Actions is { Count: 0 }) r.Actions = null;
        }

        if (item is null)
        {
            if (string.IsNullOrWhiteSpace(r.Title)) return null;
            item = new LiveActivity { Id = id };
            Items.Insert(0, item);
        }

        // solo se actualiza lo que venga en el request
        if (r.Title is not null) item.Title = r.Title;
        if (r.Subtitle is not null) item.Subtitle = r.Subtitle;
        if (r.Progress is not null) item.Progress = r.Progress;
        if (r.Glyph is not null) item.Glyph = r.Glyph;
        if (r.Source is not null) item.Source = r.Source;
        if (r.Kind is not null) item.Kind = r.Kind;
        if (r.Art is not null) item.Art = r.Art;
        if (r.Open is not null) item.Open = r.Open.Length == 0 ? null : r.Open;
        if (r.Actions is not null)
            item.Actions = r.Actions.Where(a => !string.IsNullOrWhiteSpace(a.Label)).Take(3)
                .Select(a => new ActivityAction { Id = string.IsNullOrWhiteSpace(a.Id) ? a.Label : a.Id, Label = a.Label }).ToList();
        item.UpdatedAt = DateTime.Now;
        item.Revision++;

        Reorder(item);

        var ttl = r.Ttl ?? (item.Progress >= 1 ? Settings.DoneTtlSeconds : (int?)null);
        SetTtl(id, ttl);

        while (Items.Count > Settings.MaxActivities)
            Remove(Items[^1].Id, notify: false);

        Changed?.Invoke();
        return id;
    }

    // la coloca antes de la primera con menos prioridad (o igual, porque es mas nueva)
    void Reorder(LiveActivity item)
    {
        var from = Items.IndexOf(item);
        var to = 0;
        while (to < Items.Count && (Items[to] == item || Items[to].Priority > item.Priority)) to++;
        if (to > from) to--; // ya sin contar su lugar actual
        to = Math.Clamp(to, 0, Items.Count - 1);
        if (to != from) Items.Move(from, to);
    }

    // boton tocado en la isla
    public void InvokeAction(string activityId, string actionId)
    {
        var item = Items.FirstOrDefault(a => a.Id == activityId);
        var action = item?.Actions.FirstOrDefault(a => a.Id == actionId);
        if (item is null || action is null) return;

        var before = item.Revision;
        if (item.LocalHandler is { } local) local(action.Id);
        else ActionInvoked?.Invoke(item, action);

        // al tocar un boton el aviso ya se atendio; si el handler lo volvio a mandar (ej. +5 min) se queda
        if (item.Revision == before)
        {
            _attended = item.Id;
            Remove(item.Id);
            _attended = null;
        }
    }

    public bool Remove(string id) => Remove(id, notify: true);

    // cada aviso que se va (bool: lo atendiste con un boton); para "lo que te perdiste"
    public event Action<LiveActivity, bool>? Removed;
    string? _attended;

    bool Remove(string id, bool notify)
    {
        StopTimer(id);
        var item = Items.FirstOrDefault(a => a.Id == id);
        if (item is null) return false;
        Items.Remove(item);
        Removed?.Invoke(item, item.Id == _attended);
        if (notify) Changed?.Invoke();
        return true;
    }

    void Clear()
    {
        foreach (var id in _timers.Keys.ToList()) StopTimer(id);
        Items.Clear();
        Changed?.Invoke();
    }

    // reinicia el tiempo de vida sin tocar la actividad (la barra de volumen mientras la usas)
    public void Touch(string id, int seconds)
    {
        if (Contains(id)) SetTtl(id, seconds);
    }

    void SetTtl(string id, int? seconds)
    {
        StopTimer(id);
        if (seconds is not > 0) return;

        var t = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromSeconds(seconds.Value) };
        t.Tick += (_, _) => Remove(id);
        _timers[id] = t;
        t.Start();
    }

    void StopTimer(string id)
    {
        if (!_timers.Remove(id, out var t)) return;
        t.Stop();
    }
}
