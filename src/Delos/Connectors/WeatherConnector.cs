using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;
using Windows.Devices.Geolocation;

namespace Delos.Connectors;

// clima de Open-Meteo (gratis, sin llave) cada 15 min y aviso si va a llover
public sealed class WeatherConnector : Connector
{
    const string RainId = "delos-lluvia";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // la isla los lee
    public static double? Temp { get; private set; }
    public static string? Symbol { get; private set; }
    // true: el simbolo es de la fuente de iconos de Windows; false: de Segoe UI Symbol
    public static bool SymbolIsIcon { get; private set; }
    public static string? Place { get; private set; }
    public static string? Status { get; private set; }
    public static event Action? Changed;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(15) };
    string? _city;
    (double Lat, double Lon, string Name)? _where;
    bool _rainWarned;

    public WeatherConnector(ActivityStore store) : base(store) => _timer.Tick += (_, _) => _ = RefreshAsync();

    protected override void Start()
    {
        _city = SettingsService.Current.WeatherCity;
        SettingsService.Changed += OnSettings;
        _timer.Start();
        _ = RefreshAsync();
    }

    protected override void Stop()
    {
        SettingsService.Changed -= OnSettings;
        _timer.Stop();
        _where = null;
        Temp = null;
        Symbol = Place = Status = null;
        Changed?.Invoke();
        Store.Remove(RainId);
    }

    // si cambias la ciudad en Ajustes se vuelve a buscar
    void OnSettings()
    {
        var city = SettingsService.Current.WeatherCity;
        if (city == _city) return;
        _city = city;
        _where = null;
        // el dato viejo era de otra ciudad
        Temp = null;
        Symbol = Place = Status = null;
        _rainWarned = false;
        Store.Remove(RainId);
        Changed?.Invoke();
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            _where ??= await LocateAsync();
            if (_where is not { } w)
            {
                SetStatus("Escribe tu ciudad en Ajustes → Conectores");
                return;
            }

            var url = "https://api.open-meteo.com/v1/forecast" +
                      $"?latitude={w.Lat.ToString(Inv)}&longitude={w.Lon.ToString(Inv)}" +
                      "&current=temperature_2m,weather_code,is_day" +
                      "&hourly=precipitation_probability,weather_code&forecast_hours=4&timezone=auto";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var root = doc.RootElement;
            var cur = root.GetProperty("current");
            var code = cur.GetProperty("weather_code").GetInt32();
            var day = cur.GetProperty("is_day").GetInt32() == 1;

            if (!Running) return;
            Temp = cur.GetProperty("temperature_2m").GetDouble();
            (Symbol, SymbolIsIcon) = SymbolFor(code, day);
            Place = w.Name;
            Status = null;
            Changed?.Invoke();

            CheckRain(code, root.GetProperty("hourly"));
        }
        catch
        {
            // sin internet se queda el ultimo dato
            if (Temp is null) SetStatus("No se pudo leer el clima");
        }
    }

    void SetStatus(string text)
    {
        if (!Running) return;
        Status = text;
        Changed?.Invoke();
    }

    // la proxima hora con lluvia probable (60 % o mas) mientras ahorita no llueve
    void CheckRain(int nowCode, JsonElement hourly)
    {
        if (IsWet(nowCode)) return;

        var times = hourly.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, Inv)).ToArray();
        var probs = hourly.GetProperty("precipitation_probability").EnumerateArray().Select(p => p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0).ToArray();
        var codes = hourly.GetProperty("weather_code").EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0).ToArray();

        var limit = DateTime.Now.AddHours(2);
        var hit = Enumerable.Range(0, Math.Min(times.Length, Math.Min(probs.Length, codes.Length)))
            .Where(i => times[i] <= limit && (probs[i] >= 60 || IsWet(codes[i])))
            .Select(i => (int?)i)
            .FirstOrDefault();

        if (hit is not { } h)
        {
            // ya no viene lluvia: el siguiente aviso puede salir
            _rainWarned = false;
            Store.Remove(RainId);
            return;
        }
        if (_rainWarned) return;
        _rainWarned = true;

        var when = times[h] <= DateTime.Now ? "en la próxima hora" : $"hacia las {times[h]:HH:mm}";
        Store.UpsertLocal(new ActivityRequest
        {
            Id = RainId,
            Title = "Va a llover",
            Subtitle = $"{when} · {probs[h]} %",
            Glyph = "E753",
            Source = "delos.clima",
            Kind = ActivityKinds.Info,
            Actions = new() { new() { Id = "ok", Label = "Listo" } },
            Ttl = 900,
        }, _ => Store.Remove(RainId));
    }

    async Task<(double, double, string)?> LocateAsync()
    {
        var city = _city?.Trim();
        if (!string.IsNullOrEmpty(city))
        {
            var url = $"https://geocoding-api.open-meteo.com/v1/search?count=1&language=es&format=json&name={Uri.EscapeDataString(city)}";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
            var first = r[0];
            return (first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble(), first.GetProperty("name").GetString() ?? city);
        }

        // sin ciudad: la ubicacion de Windows, si esta permitida
        try
        {
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) return null;
            var pos = await new Geolocator { DesiredAccuracy = PositionAccuracy.Default }
                .GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(10));
            var p = pos.Coordinate.Point.Position;
            return (p.Latitude, p.Longitude, "Tu ubicación");
        }
        catch { return null; }
    }

    // codigos WMO: lluvia, nieve, tormenta
    static bool IsWet(int code) => code is >= 51 and <= 67 or >= 71 and <= 86 or >= 95;

    // sol, luna y nubes con los iconos de Windows (el ☾ de Segoe UI Symbol parecia una C);
    // lluvia, nieve y tormenta no tienen icono ahi, van con Segoe UI Symbol
    static (string, bool) SymbolFor(int code, bool day) => code switch
    {
        0 or 1 => (day ? "\uE706" : "\uE708", true),
        2 or 3 or 45 or 48 => ("\uE753", true),
        >= 71 and <= 77 or 85 or 86 => ("❄", false),
        >= 95 => ("⚡", false),
        _ when IsWet(code) => ("☂", false),
        _ => ("\uE753", true),
    };
}
