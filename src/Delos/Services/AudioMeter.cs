using NAudio.CoreAudioApi;

namespace Delos.Services;

// nivel de lo que suena en las bocinas (0 a 1); para las barritas de la musica
public sealed class AudioMeter : IDisposable
{
    MMDeviceEnumerator? _enumerator;
    MMDevice? _device;
    DateTime _lastCheck;

    public float Peak()
    {
        try
        {
            // cada 3 s se revisa si cambiaste de bocinas a audifonos
            if (_device is null || DateTime.UtcNow - _lastCheck > TimeSpan.FromSeconds(3))
            {
                _lastCheck = DateTime.UtcNow;
                _enumerator ??= new MMDeviceEnumerator();
                var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (_device?.ID != def.ID)
                {
                    _device?.Dispose();
                    _device = def;
                }
                else def.Dispose();
            }
            return _device.AudioMeterInformation.MasterPeakValue;
        }
        catch
        {
            _device?.Dispose();
            _device = null;
            return 0;
        }
    }

    public void Dispose()
    {
        _device?.Dispose();
        _enumerator?.Dispose();
    }
}
