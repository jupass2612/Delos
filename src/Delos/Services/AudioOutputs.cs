using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Delos.Services;

// lista las salidas de audio y cambia la predeterminada (bocinas, audifonos, monitor...)
public static class AudioOutputs
{
    public sealed record Output(string Id, string Name, bool IsDefault);

    public static List<Output> List()
    {
        var result = new List<Output>();
        try
        {
            using var e = new MMDeviceEnumerator();
            string? def = null;
            try
            {
                using var d = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                def = d.ID;
            }
            catch { }

            foreach (var dev in e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                result.Add(new Output(dev.ID, dev.FriendlyName, dev.ID == def));
                dev.Dispose();
            }
        }
        catch { }
        return result;
    }

    // Windows no tiene API publica para esto; es la misma interfaz que usa el panel de sonido
    public static bool SetDefault(string id)
    {
        try
        {
            var config = (IPolicyConfig)new PolicyConfigClient();
            // las tres funciones: sistema, multimedia y llamadas
            for (var role = 0; role < 3; role++) Marshal.ThrowExceptionForHR(config.SetDefaultEndpoint(id, role));
            Marshal.ReleaseComObject(config);
            return true;
        }
        catch { return false; }
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    class PolicyConfigClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        // solo importa el ultimo; los demas estan para respetar el orden de la vtable
        [PreserveSig] int GetMixFormat(string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat(string id, int defaultFormat, IntPtr format);
        [PreserveSig] int ResetDeviceFormat(string id);
        [PreserveSig] int SetDeviceFormat(string id, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string id, int defaultPeriod, IntPtr defPeriod, IntPtr minPeriod);
        [PreserveSig] int SetProcessingPeriod(string id, IntPtr period);
        [PreserveSig] int GetShareMode(string id, IntPtr mode);
        [PreserveSig] int SetShareMode(string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue(string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility(string id, int visible);
    }
}
