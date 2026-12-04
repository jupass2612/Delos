using System.Windows;
using Delos.Models;
using Delos.Services;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Delos.Connectors;

// Ctrl+Alt+M silencia todos los micrófonos de Windows; tambien da el nivel para las barritas en juntas
public sealed class MicConnector : Connector, IMMNotificationClient
{
    const string Id = "delos-micro";

    static MicConnector? _current;

    // la isla los lee
    public static bool IsMuted { get; private set; }
    public static event Action? Changed;

    MMDeviceEnumerator? _enumerator;
    MMDevice? _device;

    public MicConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        _current = this;
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
        Attach();
    }

    protected override void Stop()
    {
        _current = null;
        Detach();
        try { _enumerator?.UnregisterEndpointNotificationCallback(this); } catch { }
        _enumerator?.Dispose();
        _enumerator = null;
        IsMuted = false;
        Changed?.Invoke();
        Store.Remove(Id);
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    // el micro de juntas (Teams y Zoom usan el de comunicaciones)
    void Attach()
    {
        Detach();
        try
        {
            _device = _enumerator?.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            if (_device != null)
            {
                _device.AudioEndpointVolume.OnVolumeNotification += OnVolume;
                IsMuted = _device.AudioEndpointVolume.Mute;
            }
        }
        catch { _device = null; }
        Changed?.Invoke();
    }

    void Detach()
    {
        if (_device == null) return;
        try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolume; } catch { }
        _device.Dispose();
        _device = null;
    }

    // si lo silencias desde Teams o desde Windows tambien se entera
    void OnVolume(AudioVolumeNotificationData d)
    {
        var muted = d.Muted;
        Ui(() =>
        {
            if (muted == IsMuted) return;
            IsMuted = muted;
            Changed?.Invoke();
        });
    }

    // el atajo; si el conector esta apagado no hace nada
    public static void Toggle() => _current?.SetMuted(!IsMuted);

    void SetMuted(bool mute)
    {
        if (_enumerator == null) return;
        try
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                try { d.AudioEndpointVolume.Mute = mute; } catch { }
                d.Dispose();
            }
        }
        catch { }

        IsMuted = mute;
        Changed?.Invoke();
        Store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = mute ? "Micrófono silenciado" : "Micrófono activo",
            Subtitle = "Ctrl+Alt+M",
            Glyph = mute ? "EC54" : "E720",
            Source = "delos.micro",
            Kind = mute ? ActivityKinds.Overdue : ActivityKinds.Osd,
            Ttl = 2,
        }, null);
    }

    // nivel de tu voz (0 a 1)
    public static float Peak()
    {
        try { return _current?._device?.AudioMeterInformation.MasterPeakValue ?? 0; }
        catch { return 0; }
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Capture && role == Role.Communications) Ui(Attach);
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}
