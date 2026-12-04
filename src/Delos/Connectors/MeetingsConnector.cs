using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Delos.Models;
using Delos.Services;
using static Delos.Interop.NativeMethods;

namespace Delos.Connectors;

// juntas próximas desde Outlook clásico (solo si ya está abierto)
// con el Outlook nuevo no hay forma de leerlo, entonces no hace nada
public sealed partial class MeetingsConnector : Connector
{
    const int CalendarFolder = 9; // olFolderCalendar
    static readonly TimeSpan Ahead = TimeSpan.FromMinutes(15);
    static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly HashSet<string> _shown = new();

    [GeneratedRegex(@"https://teams\.microsoft\.com/l/meetup-join/[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex TeamsLink();

    public MeetingsConnector(ActivityStore store) : base(store)
    {
        _timer.Tick += (_, _) => Check();
    }

    protected override void Start()
    {
        _timer.Start();
        Check();
    }

    protected override void Stop()
    {
        _timer.Stop();
        foreach (var id in _shown) Store.Remove(id);
        _shown.Clear();
    }

    void Check()
    {
        var current = new HashSet<string>();
        foreach (var m in UpcomingMeetings())
        {
            var id = $"meet-{m.Key.GetHashCode():X}";
            current.Add(id);

            var mins = (int)Math.Ceiling((m.Start - DateTime.Now).TotalMinutes);
            var when = mins > 0 ? $"en {mins} min" : "ahora";
            var url = m.JoinUrl;

            Store.UpsertLocal(new ActivityRequest
            {
                Id = id,
                Title = m.Subject,
                Subtitle = when,
                Glyph = "E714",
                Source = "delos.juntas",
                Kind = ActivityKinds.Meeting,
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

    sealed record Meeting(string Key, string Subject, DateTime Start, string? JoinUrl);

    static List<Meeting> UpcomingMeetings()
    {
        var list = new List<Meeting>();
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

                    list.Add(new Meeting($"{subject}|{start:O}", subject, start, url));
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
