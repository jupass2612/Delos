using System.Media;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// temporizador rápido: la cuenta regresiva vive en la isla
public sealed class TimerService
{
    const string Id = "delos-timer";
    readonly ActivityStore _store;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    DateTime _end;
    TimeSpan _total;

    public TimerService(ActivityStore store)
    {
        _store = store;
        _tick.Tick += (_, _) => Tick();
    }

    public bool Running => _tick.IsEnabled;
    public event Action? StateChanged;

    public void Start(int minutes)
    {
        _total = TimeSpan.FromMinutes(minutes);
        _end = DateTime.Now + _total;
        _tick.Start();
        Update();
        StateChanged?.Invoke();
    }

    // +5 min: si ya termino, arranca uno nuevo de 5
    public void AddFive()
    {
        if (!Running)
        {
            Start(5);
            return;
        }
        _end += TimeSpan.FromMinutes(5);
        _total += TimeSpan.FromMinutes(5);
        Update();
    }

    public void Stop()
    {
        _tick.Stop();
        _store.Remove(Id);
        StateChanged?.Invoke();
    }

    void Tick()
    {
        if (_end - DateTime.Now <= TimeSpan.Zero) Finish();
        else Update();
    }

    void Update()
    {
        var left = _end - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        var done = 1 - left.TotalSeconds / _total.TotalSeconds;

        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = "Temporizador",
            Subtitle = $"{(int)left.TotalMinutes:00}:{left.Seconds:00}",
            Progress = Math.Clamp(done, 0, 0.99),
            Glyph = "E916",
            Source = "delos.temporizador",
            Kind = ActivityKinds.Progress,
            Actions = new() { new() { Id = "plus5", Label = "+5 min" }, new() { Id = "stop", Label = "Detener" } },
        }, OnAction);
    }

    void Finish()
    {
        _tick.Stop();
        try { SystemSounds.Asterisk.Play(); } catch { }

        // se queda hasta que lo atiendas
        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = "¡Tiempo!",
            Subtitle = $"Terminó el temporizador de {Math.Round(_total.TotalMinutes)} min",
            Progress = 1,
            Glyph = "E916",
            Source = "delos.temporizador",
            Kind = ActivityKinds.Overdue,
            Actions = new() { new() { Id = "stop", Label = "Listo" }, new() { Id = "plus5", Label = "+5 min" } },
            Ttl = 0,
        }, OnAction);
        StateChanged?.Invoke();
    }

    void OnAction(string action)
    {
        if (action == "plus5") AddFive();
        else Stop();
    }
}
