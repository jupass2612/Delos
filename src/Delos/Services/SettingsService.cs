using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Delos.Services;

// lo que se guarda en %APPDATA%\Delos\settings.json
public sealed class UserSettings
{
    public string Theme { get; set; } = "carbon";
    public bool HideOnFullscreen { get; set; } = true;

    // rapido / normal / lento
    public string OpenSpeed { get; set; } = "normal";

    // conectores de Windows
    public bool DownloadsConnector { get; set; } = true;
    public bool BluetoothConnector { get; set; } = true;
    public bool PrivacyConnector { get; set; } = true;
    public bool MeetingsConnector { get; set; } = true;
    public bool OsdConnector { get; set; } = true;
    public bool BatteryConnector { get; set; } = true;
    public bool NetworkConnector { get; set; } = true;
    public bool ScreenshotConnector { get; set; } = true;
    public bool ClipboardConnector { get; set; } = true;
    public bool CapsLockConnector { get; set; } = true;
    public bool PerformanceConnector { get; set; } = true;
    public bool WeatherConnector { get; set; } = true;
    public bool MicConnector { get; set; } = true;
    public bool ServersConnector { get; set; } = true;
    public bool GitHubConnector { get; set; } = true;
    public bool WindowsUpdateConnector { get; set; } = true;

    // hosts separados por coma; host:puerto prueba ese puerto en lugar de ping
    public string? Servers { get; set; }

    // owner/repo separados por coma
    public string? GitHubRepos { get; set; }

    // token cifrado con la cuenta de Windows (DPAPI); nunca en texto plano
    public string? GitHubTokenProtected { get; set; }

    // ciudad del clima; vacia = ubicacion de Windows
    public string? WeatherCity { get; set; }

    // barritas que se mueven con la musica
    public bool Visualizer { get; set; } = true;

    // enlace publicado del calendario (.ics); sirve con el Outlook nuevo
    public string? MeetingsIcsUrl { get; set; }

    // donde sale la isla: primary, active (donde trabajas) o el nombre de una pantalla (\\.\DISPLAY2)
    public string Screen { get; set; } = "primary";

    // varias pantallas: mini isla en las demas y avisos urgentes en todas
    public bool MiniIslands { get; set; } = true;
    public bool UrgentEverywhere { get; set; } = true;

    // ya se mostro el aviso de bienvenida
    public bool WelcomeShown { get; set; }

    // abrir 3 s solo con juntas y avisos en rojo
    public bool Peek { get; set; } = true;
    // segunda actividad en un circulito aparte
    public bool Bubble { get; set; } = true;
    // sin nada que mostrar la isla se esconde y sale por el borde de arriba
    public bool AutoHide { get; set; }

    // chica / normal / grande
    public string IslandSize { get; set; } = "normal";

    // formato al tomar un color: hex, rgb, hsl, wpf, argb (el ultimo que elegiste)
    public string ColorFormat { get; set; } = "hex";

    // generador de contraseñas
    public int PasswordLength { get; set; } = 20;
    public bool PasswordSymbols { get; set; } = true;
    public bool PasswordAvoidAmbiguous { get; set; } = true;

    // para enseñar las novedades una vez despues de actualizar
    public string? LastVersion { get; set; }

    // pistas de cada pestaña que ya viste
    public List<string>? HintsSeen { get; set; }

    // es / en; vacio = el de Windows
    public string? Language { get; set; }

    // atajos elegidos por accion (toggle, hide, mic, color, settings): "Ctrl+Alt+Space", "" = sin atajo; sin entrada = de fabrica
    public Dictionary<string, string>? Hotkeys { get; set; }
}

public static class SettingsService
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "Delos";

    public static UserSettings Current { get; private set; } = new();
    public static event Action? Changed;

    // ms que el cursor debe quedarse encima para abrir la isla
    public static int DwellMs => Current.OpenSpeed switch
    {
        // mas lento para que no se abra al pasar de largo
        "rapido" => 400,
        "lento" => 1000,
        _ => 650,
    };

    public static void Load()
    {
        try
        {
            // se jala la config de la ruta vieja si existe
            if (!File.Exists(AppPaths.Settings) && File.Exists(AppPaths.LegacySettings))
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                File.Copy(AppPaths.LegacySettings, AppPaths.Settings);
            }

            if (File.Exists(AppPaths.Settings))
                Current = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(AppPaths.Settings), Json) ?? new();
        }
        catch
        {
            // config rota, se usan los defaults
            Current = new();
        }
    }

    // solo esta cuenta de Windows en esta PC puede leerlo
    public static string? GitHubToken
    {
        get
        {
            if (string.IsNullOrEmpty(Current.GitHubTokenProtected)) return null;
            try
            {
                var raw = System.Security.Cryptography.ProtectedData.Unprotect(
                    Convert.FromBase64String(Current.GitHubTokenProtected), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return System.Text.Encoding.UTF8.GetString(raw);
            }
            catch { return null; }
        }
        set
        {
            var protectedText = string.IsNullOrWhiteSpace(value) ? null : Convert.ToBase64String(
                System.Security.Cryptography.ProtectedData.Protect(
                    System.Text.Encoding.UTF8.GetBytes(value.Trim()), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Update(s => s.GitHubTokenProtected = protectedText);
        }
    }

    public static void Update(Action<UserSettings> change)
    {
        change(Current);
        Save();
        Changed?.Invoke();
    }

    // escala de la isla segun el tamaño elegido
    public static double IslandScale => Current.IslandSize switch
    {
        "chica" => 0.88,
        "grande" => 1.18,
        _ => 1.0,
    };

    // ---------- exportar / importar ----------

    // lo que es de esta PC no viaja: token (cifrado con esta cuenta), pantalla y bienvenida
    public static void Export(string path)
    {
        var copy = JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(Current, Json), Json)!;
        copy.GitHubTokenProtected = null;
        copy.Screen = "primary";
        File.WriteAllText(path, JsonSerializer.Serialize(copy, Json));
    }

    // regresa null si salio bien, o el error para enseñarlo
    public static string? Import(string path)
    {
        try
        {
            var incoming = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path), Json);
            if (incoming is null) return "El archivo está vacío.";
            incoming.GitHubTokenProtected = Current.GitHubTokenProtected;
            incoming.Screen = Current.Screen;
            incoming.WelcomeShown = true;
            Current = incoming;
            Save();
            Changed?.Invoke();
            return null;
        }
        catch (JsonException) { return "No es un archivo de configuración de Delos."; }
        catch (Exception ex) { return ex.Message; }
    }

    public static void Reset()
    {
        Current = new();
        Save();
        StartWithWindows = false;
        Changed?.Invoke();
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(Current, Json));
        }
        catch { /* si no se puede guardar no pasa nada */ }
    }

    // el registro es la fuente de verdad para "abrir con Windows"
    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (value && Environment.ProcessPath is { } exe) key.SetValue(RunName, $"\"{exe}\"");
                else key.DeleteValue(RunName, throwOnMissingValue: false);
            }
            catch { /* politica de la empresa puede bloquearlo */ }
        }
    }
}
