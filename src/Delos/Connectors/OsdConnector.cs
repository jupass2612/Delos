using System.Management;
using System.Windows;
using Delos.Models;
using Delos.Services;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Delos.Connectors;

// barra de volumen y brillo en la isla al cambiarlos
public sealed class OsdConnector : Connector, IMMNotificationClient
{
    const string Id = "delos-osd";

    MMDeviceEnumerator? _enumerator;
    MMDevice? _device;
    ManagementEventWatcher? _brightness;

    public OsdConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
        AttachDefaultDevice();

        // el brillo solo existe en la pantalla de la laptop; en monitores externos no hay evento
        try
        {
            _brightness = new ManagementEventWatcher(new ManagementScope(@"root\wmi"),
                new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            _brightness.EventArrived += (_, e) =>
            {
                var level = Convert.ToInt32(e.NewEvent["Brightness"]);
                Ui(() => Show("Brillo", level / 100.0, "E706"));
            };
            _brightness.Start();
        }
        catch
        {
            _brightness = null;
        }
    }

    protected override void Stop()
    {
        DetachDevice();
        try { _enumerator?.UnregisterEndpointNotificationCallback(this); } catch { }
        _enumerator?.Dispose();
        _enumerator = null;
        try { _brightness?.Stop(); } catch { }
        _brightness?.Dispose();
        _brightness = null;
        Store.Remove(Id);
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    void AttachDefaultDevice()
    {
        DetachDevice();
        try
        {
            _device = _enumerator?.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_device != null) _device.AudioEndpointVolume.OnVolumeNotification += OnVolume;
        }
        catch { _device = null; }
    }

    void DetachDevice()
    {
        if (_device == null) return;
        try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolume; } catch { }
        _device.Dispose();
        _device = null;
    }

    // llega en otro hilo
    void OnVolume(AudioVolumeNotificationData d)
    {
        var level = d.MasterVolume;
        var muted = d.Muted;
        Ui(() =>
        {
            if (muted) Show("Silencio", 0, "E74F");
            else Show("Volumen", level, level < 0.01 ? "E74F" : "E767");
        });
    }

    void Show(string title, double level, string glyph)
    {
        if (!Running) return;
        Store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = title,
            Subtitle = "",
            Progress = Math.Clamp(level, 0, 1),
            Glyph = glyph,
            Source = "delos.osd",
            Open = glyph == "E706" ? "ms-settings:display" : "ms-settings:sound",
            Kind = ActivityKinds.Osd,
            // cada cambio reinicia los 2 s
            Ttl = 2,
        }, null);
    }

    // si cambias de bocinas a audífonos se escucha el nuevo dispositivo
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) Ui(AttachDefaultDevice);
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}
