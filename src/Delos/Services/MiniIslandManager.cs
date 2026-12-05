using System.Windows;
using System.Windows.Threading;
using Delos.Models;
using Microsoft.Win32;

namespace Delos.Services;

// una mini isla en cada pantalla donde no esta la principal; los avisos urgentes salen en todas
public sealed class MiniIslandManager : IDisposable
{
    readonly IslandWindow _island;
    readonly ActivityStore _store;
    readonly MediaService _media;
    // un solo medidor de audio para todas las mini islas
    readonly AudioMeter _meter = new();
    readonly Dictionary<string, MiniIslandWindow> _minis = new();
    // urgentes que ya se anunciaron (para no repetirlos cada que se actualizan)
    readonly HashSet<string> _announced = new();
    readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public MiniIslandManager(IslandWindow island, ActivityStore store, MediaService media)
    {
        _island = island;
        _store = store;
        _media = media;
        // MediaService avisa desde otro hilo
        _media.Changed += () => Application.Current?.Dispatcher.BeginInvoke(UpdateMinimal);

        // lo que ya estaba al abrir no se anuncia
        foreach (var a in _store.Items.Where(IsUrgent)) _announced.Add(a.Id);

        _island.PlacementChanged += Rebuild;
        _store.Changed += OnActivities;
        SettingsService.Changed += Rebuild;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _fullscreenTimer.Tick += (_, _) => ApplyVisibility();
        _fullscreenTimer.Start();
        Rebuild();
    }

    // juntas y lo que sale en rojo; el aviso de micro silenciado no (lo pediste tu con el atajo)
    static bool IsUrgent(LiveActivity a) => ActivityKinds.IsUrgent(a);

    void OnDisplayChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(Rebuild);

    // una ventana por pantalla (menos las que ya no existen)
    void Rebuild()
    {
        var s = SettingsService.Current;
        var wanted = s.MiniIslands || s.UrgentEverywhere
            ? System.Windows.Forms.Screen.AllScreens.Select(x => x.DeviceName).ToHashSet()
            : new HashSet<string>();

        foreach (var gone in _minis.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _minis[gone].Close();
            _minis.Remove(gone);
        }

        foreach (var name in wanted.Where(n => !_minis.ContainsKey(n)))
        {
            var mini = new MiniIslandWindow(name);
            mini.OpenRequested += _island.OpenOn;
            _minis[name] = mini;
            mini.Show();
        }

        foreach (var m in _minis.Values)
        {
            m.ShowIdle = s.MiniIslands;
            m.PositionWindow();
        }
        ApplyVisibility();
        UpdateMinimal();
    }

    // la de la pantalla de la principal no se ve; tampoco si esa pantalla tiene algo en pantalla completa
    bool ShouldShow(MiniIslandWindow m)
    {
        if (_island.UserHidden) return false;
        if (m.DeviceName == _island.CurrentScreen) return false;
        return !(SettingsService.Current.HideOnFullscreen && m.Handle != IntPtr.Zero && IslandWindow.ForegroundIsFullscreen(m.Handle));
    }

    void ApplyVisibility()
    {
        foreach (var m in _minis.Values)
        {
            var show = ShouldShow(m);
            if (show && !m.IsVisible)
            {
                m.Show();
                m.PositionWindow();
            }
            else if (!show && m.IsVisible) m.Hide();
        }
    }

    // lo mismo que la principal, en chiquito: la actividad de arriba y la musica
    void UpdateMinimal()
    {
        var top = _store.Items.FirstOrDefault(a => a.Kind != ActivityKinds.Osd);
        var playing = _media.HasSession && _media.IsPlaying;
        foreach (var m in _minis.Values) m.ShowMinimal(top, playing ? _media.Art : null, playing, _meter.Peak);
    }

    void OnActivities()
    {
        UpdateMinimal();
        if (!SettingsService.Current.UrgentEverywhere)
        {
            _announced.Clear();
            foreach (var a in _store.Items.Where(IsUrgent)) _announced.Add(a.Id);
            return;
        }

        // los que ya no estan pueden volver a anunciarse
        _announced.IntersectWith(_store.Items.Where(IsUrgent).Select(a => a.Id));

        foreach (var a in _store.Items.Where(IsUrgent).ToList())
        {
            if (!_announced.Add(a.Id)) continue;
            foreach (var m in _minis.Values.Where(m => m.IsVisible)) m.Alert(a);
        }
    }

    public void Dispose()
    {
        _fullscreenTimer.Stop();
        _island.PlacementChanged -= Rebuild;
        _store.Changed -= OnActivities;
        SettingsService.Changed -= Rebuild;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        foreach (var m in _minis.Values) m.Close();
        _minis.Clear();
        _meter.Dispose();
    }
}
