using System.Collections.ObjectModel;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// guarda las live activities, todo corre en el hilo de UI
public sealed class ActivityStore
{
    readonly Dispatcher _ui;
    readonly Dictionary<string, DispatcherTimer> _timers = new();

    public ObservableCollection<LiveActivity> Items { get; } = new();
    public event Action? Changed;

    public ActivityStore(Dispatcher ui) => _ui = ui;

    // la mas reciente va primero
    public LiveActivity? Top => Items.Count > 0 ? Items[0] : null;

    public Task<string?> UpsertAsync(ActivityRequest r) => _ui.InvokeAsync(() => Upsert(r)).Task;
    public Task<bool> RemoveAsync(string id) => _ui.InvokeAsync(() => Remove(id)).Task;
    public Task ClearAsync() => _ui.InvokeAsync(Clear).Task;
    public Task<List<ActivityDto>> SnapshotAsync() => _ui.InvokeAsync(() => Items.Select(ActivityDto.From).ToList()).Task;

    // regresa null si es nueva y no trae titulo
    string? Upsert(ActivityRequest r)
    {
        var id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N")[..8] : r.Id.Trim();
        var item = Items.FirstOrDefault(a => a.Id == id);

        if (item is null)
        {
            if (string.IsNullOrWhiteSpace(r.Title)) return null;
            item = new LiveActivity { Id = id };
            Items.Insert(0, item);
        }
        else
        {
            var idx = Items.IndexOf(item);
            if (idx > 0) Items.Move(idx, 0);
        }

        // solo se actualiza lo que venga en el request
        if (r.Title is not null) item.Title = r.Title;
        if (r.Subtitle is not null) item.Subtitle = r.Subtitle;
        if (r.Progress is not null) item.Progress = r.Progress;
        if (r.Glyph is not null) item.Glyph = r.Glyph;
        if (r.Source is not null) item.Source = r.Source;
        item.UpdatedAt = DateTime.Now;

        var ttl = r.Ttl ?? (item.Progress >= 1 ? Settings.DoneTtlSeconds : (int?)null);
        SetTtl(id, ttl);

        while (Items.Count > Settings.MaxActivities)
            Remove(Items[^1].Id, notify: false);

        Changed?.Invoke();
        return id;
    }

    bool Remove(string id) => Remove(id, notify: true);

    bool Remove(string id, bool notify)
    {
        StopTimer(id);
        var item = Items.FirstOrDefault(a => a.Id == id);
        if (item is null) return false;
        Items.Remove(item);
        if (notify) Changed?.Invoke();
        return true;
    }

    void Clear()
    {
        foreach (var id in _timers.Keys.ToList()) StopTimer(id);
        Items.Clear();
        Changed?.Invoke();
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
