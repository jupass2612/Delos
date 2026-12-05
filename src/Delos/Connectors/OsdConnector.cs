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

    static OsdConnector? _current;

    // la isla lo usa para la barra interactiva
    public const string ActivityId = Id;
    public static bool IsBrightness { get; private set; }
    public static double Level { get; private set; }
    public static bool Muted { get; private set; }

    public OsdConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        _current = this;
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
                Ui(() =>
                {
                    IsBrightness = true;
                    Level = level / 100.0;
                    Show("Brillo", level / 100.0, "E706");
                });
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
        _current = null;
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
            IsBrightness = false;
            Level = level;
            Muted = muted;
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

    // ---------- desde la isla ----------

    // mientras tengas el cursor encima no se quita
    public static void KeepAlive() => _current?.Store.Touch(Id, 2);

    public static void SetVolume(double level)
    {
        var dev = _current?._device;
        if (dev == null) return;
        try
        {
            dev.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1);
            // subirle con la barra quita el silencio, igual que en Windows
            if (level > 0 && dev.AudioEndpointVolume.Mute) dev.AudioEndpointVolume.Mute = false;
        }
        catch { }
    }

    public static void ToggleMute()
    {
        var dev = _current?._device;
        if (dev == null) return;
        try { dev.AudioEndpointVolume.Mute = !dev.AudioEndpointVolume.Mute; } catch { }
    }

    // WMI tarda; si arrastras rapido solo se manda el ultimo valor
    static int? _pendingBrightness;
    static bool _sendingBrightness;

    public static void SetBrightness(double level)
    {
        _pendingBrightness = (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
        if (_sendingBrightness) return;
        _sendingBrightness = true;
        Task.Run(() =>
        {
            try
            {
                while (_pendingBrightness is { } pct)
                {
                    _pendingBrightness = null;
                    try
                    {
                        using var cls = new ManagementClass(new ManagementScope(@"root\wmi"), new ManagementPath("WmiMonitorBrightnessMethods"), null);
                        foreach (ManagementObject m in cls.GetInstances())
                            using (m) m.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)pct });
                    }
                    catch { }
                }
            }
            finally { _sendingBrightness = false; }
        });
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
