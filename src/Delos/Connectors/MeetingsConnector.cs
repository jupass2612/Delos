using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Delos.Calendar;
using Delos.Models;
using Delos.Services;
using static Delos.Interop.NativeMethods;

namespace Delos.Connectors;

// juntas próximas de dos fuentes:
// - el enlace .ics publicado del calendario (sirve con el Outlook nuevo)
// - Outlook clásico, si ya está abierto
public sealed partial class MeetingsConnector : Connector
{
    const int CalendarFolder = 9; // olFolderCalendar
    static readonly TimeSpan Ahead = TimeSpan.FromMinutes(15);
    static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly DispatcherTimer _icsTimer = new() { Interval = TimeSpan.FromMinutes(10) };
    readonly HashSet<string> _shown = new();

    // ultima descarga del .ics
    List<Meeting> _icsMeetings = new();
    string? _icsUrl;

    [GeneratedRegex(@"https://teams\.microsoft\.com/l/meetup-join/[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex TeamsLink();

    public MeetingsConnector(ActivityStore store) : base(store)
    {
        _timer.Tick += (_, _) => Check();
        _icsTimer.Tick += async (_, _) => await RefreshIcsAsync();
        SettingsService.Changed += OnSettingsChanged;
    }

    protected override void Start()
    {
        _timer.Start();
        _icsTimer.Start();
        _ = RefreshIcsAsync();
        Check();
    }

    protected override void Stop()
    {
        _timer.Stop();
        _icsTimer.Stop();
        foreach (var id in _shown) Store.Remove(id);
        _shown.Clear();
    }

    // si cambian el enlace se baja de nuevo
    void OnSettingsChanged()
    {
        if (Running && SettingsService.Current.MeetingsIcsUrl != _icsUrl) _ = RefreshIcsAsync();
    }

    async Task RefreshIcsAsync()
    {
        _icsUrl = SettingsService.Current.MeetingsIcsUrl;
        if (string.IsNullOrWhiteSpace(_icsUrl))
        {
            _icsMeetings = new();
            return;
        }

        try
        {
            // Outlook lo publica como webcal://
            var url = _icsUrl.Trim().Replace("webcal://", "https://", StringComparison.OrdinalIgnoreCase);
            var text = await Http.GetStringAsync(url);
            var today = DateOnly.FromDateTime(DateTime.Now);
            _icsMeetings = Ics.Expand(text, today, today.AddDays(1)).Where(m => !m.AllDay).ToList();
            LastIcsError = null;
        }
        catch (Exception ex)
        {
            // se queda con la ultima lista buena
            LastIcsError = ex.Message;
        }
        if (Running) Check();
    }

    // para mostrarlo en Ajustes
    public static string? LastIcsError { get; private set; }

    void Check()
    {
        var now = DateTime.Now;
        var upcoming = _icsMeetings
            .Where(m => m.Start >= now - Grace && m.Start <= now + Ahead)
            .Select(m => (Key: $"{m.Title}|{m.Start:yyyyMMddHHmm}", m.Title, m.Start, m.JoinUrl))
            .Concat(OutlookMeetings())
            // la misma junta puede venir de las dos fuentes
            .GroupBy(m => m.Key)
            .Select(g => g.OrderByDescending(m => m.JoinUrl != null).First())
            .ToList();

        var current = new HashSet<string>();
        foreach (var m in upcoming)
        {
            var id = $"meet-{m.Key.GetHashCode():X}";
            current.Add(id);

            var mins = (int)Math.Ceiling((m.Start - now).TotalMinutes);
            var url = m.JoinUrl;

            Store.UpsertLocal(new ActivityRequest
            {
                Id = id,
                Title = m.Title,
                Subtitle = mins > 0 ? $"en {mins} min" : "ahora",
                Glyph = "E714",
                Source = "delos.juntas",
                Kind = ActivityKinds.Meeting,
                // clic: entra a la junta; sin enlace abre Teams
                Open = url ?? "msteams:",
                Actions = url is null ? new() : new() { new() { Id = "join", Label = "Unirme" } },
            }, action =>
            {
                if (action == "join" && url is not null) OpenShell(url);
                Store.Remove(id);
            });
        }

        // las que ya pasaron se quitan
        foreach (var old in _shown.Except(current).ToList()) Store.Remove(old);
        _shown.Clear();
        _shown.UnionWith(current);
    }

    static List<(string Key, string Title, DateTime Start, string? JoinUrl)> OutlookMeetings()
    {
        var list = new List<(string, string, DateTime, string?)>();
        object? outlook = null;
        try
        {
            if (CLSIDFromProgID("Outlook.Application", out var clsid) != 0) return list;
            if (GetActiveObject(ref clsid, IntPtr.Zero, out outlook) != 0 || outlook is null) return list;

            dynamic app = outlook;
            dynamic items = app.GetNamespace("MAPI").GetDefaultFolder(CalendarFolder).Items;
            items.IncludeRecurrences = true;
            items.Sort("[Start]");

            // Outlook filtra con el formato de fecha de Windows
            var from = DateTime.Now - Grace;
            var to = DateTime.Now + Ahead;
            var filter = $"[Start] >= '{from.ToString("g", CultureInfo.CurrentCulture)}' AND [Start] <= '{to.ToString("g", CultureInfo.CurrentCulture)}'";
            dynamic found = items.Restrict(filter);

            dynamic? item = found.GetFirst();
            var guard = 0;
            while (item is not null && guard++ < 20)
            {
                try
                {
                    DateTime start = item.Start;
                    string subject = item.Subject ?? "Junta";
                    string? url = null;
                    try { url = TeamsLink().Match((string)(item.Body ?? "")).Value is { Length: > 0 } u ? u : null; }
                    catch { /* algunas politicas bloquean leer el cuerpo */ }

                    list.Add(($"{subject}|{start:yyyyMMddHHmm}", subject, start, url));
                }
                catch { }
                item = found.GetNext();
            }
        }
        catch { /* Outlook ocupado o sin calendario */ }
        finally
        {
            if (outlook is not null && Marshal.IsComObject(outlook)) Marshal.ReleaseComObject(outlook);
        }
        return list;
    }
}
