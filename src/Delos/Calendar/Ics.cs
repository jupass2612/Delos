using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Delos.Calendar;

// copiado de Cronos (Cronos.Core/Planning/Ics.cs); si se corrige alla, copiarlo aca

// una junta ya en hora local
public sealed record Meeting(string Uid, string Title, DateTime Start, DateTime End, bool AllDay, string Location, string? JoinUrl)
{
    public DateOnly Date => DateOnly.FromDateTime(Start);
    public int Minutes => AllDay ? 0 : (int)Math.Max(0, (End - Start).TotalMinutes);
}

// lee el calendario publicado de Outlook (.ics): eventos, repeticiones, excepciones y zonas horarias
public static class Ics
{
    sealed class Ev
    {
        public string Uid = "", Summary = "", Location = "", Description = "", Status = "";
        // en la zona del evento; se convierten a la local al final para respetar cambios de horario
        public DateTime Start, End;
        public TimeZoneInfo? Zone;
        public bool AllDay, HasEnd;
        public TimeSpan? Duration;
        public string? RRule, JoinUrl;
        public DateTime? RecurrenceId;
        public List<DateTime> ExDates = new();
    }

    static readonly Regex TeamsRx = new(@"https://teams\.microsoft\.com/l/meetup-join/[^\s""<>\\]+", RegexOptions.Compiled);
    static readonly Regex UrlRx = new(@"https?://[^\s""<>\\]+", RegexOptions.Compiled);

    // las juntas entre from y to (fechas locales), ordenadas; target = zona a la que se convierten (la de la PC)
    public static List<Meeting> Expand(string ics, DateOnly from, DateOnly to, TimeZoneInfo? target = null)
    {
        target ??= TimeZoneInfo.Local;
        var events = Parse(ics, target);
        var overrides = events.Where(e => e.RecurrenceId != null).ToList();
        var result = new List<Meeting>();
        var lo = from.ToDateTime(TimeOnly.MinValue);
        var hi = to.ToDateTime(TimeOnly.MaxValue);

        foreach (var e in events.Where(e => e.RecurrenceId == null))
        {
            if (e.Status == "CANCELLED") continue;
            var length = e.HasEnd ? e.End - e.Start : e.Duration ?? (e.AllDay ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(30));
            var moved = overrides.Where(o => o.Uid == e.Uid).Select(o => o.RecurrenceId!.Value).ToHashSet();

            // el rango se revisa con un día de holgura porque las repeticiones van en la zona del evento
            foreach (var raw in Occurrences(e, hi.AddDays(1)))
            {
                var start = Local(raw, e.Zone, target);
                if (start + length < lo || start > hi) continue;
                if (e.ExDates.Contains(start) || moved.Contains(start)) continue;
                result.Add(ToMeeting(e, start, length));
            }
        }

        // las que se movieron o se editaron una sola vez
        foreach (var o in overrides)
        {
            if (o.Status == "CANCELLED") continue;
            var length = o.HasEnd ? o.End - o.Start : o.Duration ?? TimeSpan.FromMinutes(30);
            var start = Local(o.Start, o.Zone, target);
            if (start + length < lo || start > hi) continue;
            result.Add(ToMeeting(o, start, length));
        }

        return result.OrderBy(m => m.Start).ThenBy(m => m.Title).ToList();
    }

    static DateTime Local(DateTime raw, TimeZoneInfo? zone, TimeZoneInfo target)
    {
        if (zone == null) return raw;
        try { return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(raw, DateTimeKind.Unspecified), zone, target); }
        catch (ArgumentException) { return raw; }
    }

    static Meeting ToMeeting(Ev e, DateTime start, TimeSpan length) =>
        new(e.Uid, e.Summary.Length > 0 ? e.Summary : "(Sin título)", start, start + length, e.AllDay, e.Location, e.JoinUrl);

    // ===== lectura =====

    static List<Ev> Parse(string ics, TimeZoneInfo target)
    {
        var list = new List<Ev>();
        Ev? cur = null;
        foreach (var line in Unfold(ics))
        {
            if (line == "BEGIN:VEVENT") { cur = new Ev(); continue; }
            if (line == "END:VEVENT")
            {
                if (cur != null)
                {
                    cur.JoinUrl = FindJoin(cur.Location + "\n" + cur.Description);
                    list.Add(cur);
                }
                cur = null;
                continue;
            }
            if (cur == null) continue;

            var colon = IndexOfValue(line);
            if (colon < 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var parts = head.Split(';');
            var name = parts[0].ToUpperInvariant();
            var prm = parts.Skip(1).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1].Trim('"'));

            switch (name)
            {
                case "UID": cur.Uid = value; break;
                case "SUMMARY": cur.Summary = Unescape(value); break;
                case "LOCATION": cur.Location = Unescape(value); break;
                case "DESCRIPTION": cur.Description = Unescape(value); break;
                case "STATUS": cur.Status = value.ToUpperInvariant(); break;
                case "RRULE": cur.RRule = value; break;
                case "DTSTART":
                    cur.Start = ParseRaw(value, prm, out cur.Zone, out cur.AllDay);
                    break;
                case "DTEND":
                    cur.End = ParseRaw(value, prm, out _, out _);
                    cur.HasEnd = true;
                    break;
                case "DURATION":
                    cur.Duration = ParseDuration(value);
                    break;
                case "RECURRENCE-ID":
                    cur.RecurrenceId = ParseDate(value, prm, target, out _);
                    break;
                case "EXDATE":
                    foreach (var v in value.Split(','))
                        cur.ExDates.Add(ParseDate(v, prm, target, out _));
                    break;
                case "X-MICROSOFT-SKYPETEAMSMEETINGURL":
                case "X-MICROSOFT-ONLINEMEETINGEXTERNALLINK":
                    if (value.StartsWith("http")) cur.JoinUrl = value;
                    break;
            }
        }
        return list;
    }

    // el valor empieza en el primer ':' que no está entre comillas
    static int IndexOfValue(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    // las líneas largas siguen en la de abajo empezando con espacio
    static IEnumerable<string> Unfold(string ics)
    {
        var sb = new StringBuilder();
        foreach (var raw in ics.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                sb.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(raw.TrimEnd('\r'));
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    static string Unescape(string v) =>
        v.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    static string? FindJoin(string text)
    {
        var m = TeamsRx.Match(text);
        if (m.Success) return m.Value;
        var any = UrlRx.Matches(text).Select(x => x.Value).FirstOrDefault(u => u.Contains("zoom.us/j") || u.Contains("meet.google.com"));
        return any;
    }

    // la fecha tal como viene y su zona (null = día completo u hora flotante)
    static DateTime ParseRaw(string v, Dictionary<string, string> prm, out TimeZoneInfo? zone, out bool allDay)
    {
        v = v.Trim();
        zone = null;
        allDay = (prm.TryGetValue("VALUE", out var kind) && kind == "DATE") || v.Length == 8;
        if (allDay)
            return DateTime.ParseExact(v[..8], "yyyyMMdd", CultureInfo.InvariantCulture);

        var dt = DateTime.ParseExact(v.TrimEnd('Z')[..15], "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        if (v.EndsWith("Z")) zone = TimeZoneInfo.Utc;
        else if (prm.TryGetValue("TZID", out var tzid)) zone = FindZone(tzid);
        return dt;
    }

    // ya en la zona local
    static DateTime ParseDate(string v, Dictionary<string, string> prm, TimeZoneInfo target, out bool allDay)
    {
        var raw = ParseRaw(v, prm, out var zone, out allDay);
        return Local(raw, zone, target);
    }

    // Outlook manda nombres de Windows ("Central Standard Time (Mexico)"); otros mandan IANA ("America/Mexico_City")
    static TimeZoneInfo? FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { }
        catch (InvalidTimeZoneException) { }
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win))
            try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch (Exception) { }
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana))
            try { return TimeZoneInfo.FindSystemTimeZoneById(iana); } catch (Exception) { }
        return id.Equals("UTC", StringComparison.OrdinalIgnoreCase) ? TimeZoneInfo.Utc : null;
    }

    static TimeSpan? ParseDuration(string v)
    {
        // P1D, PT1H30M, PT45M
        var m = Regex.Match(v, @"^-?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$");
        if (!m.Success) return null;
        int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
        return new TimeSpan(G(1) * 7 + G(2), G(3), G(4), G(5));
    }

    // ===== repeticiones (RRULE) =====

    static readonly Dictionary<string, DayOfWeek> Days = new()
    {
        ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday, ["TH"] = DayOfWeek.Thursday,
        ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday, ["SU"] = DayOfWeek.Sunday
    };

    static IEnumerable<DateTime> Occurrences(Ev e, DateTime hi)
    {
        if (e.RRule == null)
        {
            yield return e.Start;
            yield break;
        }
        var r = e.RRule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
        var freq = r.GetValueOrDefault("FREQ", "DAILY");
        var interval = int.TryParse(r.GetValueOrDefault("INTERVAL"), out var iv) && iv > 0 ? iv : 1;
        int? count = int.TryParse(r.GetValueOrDefault("COUNT"), out var c) ? c : null;
        DateTime? until = null;
        if (r.TryGetValue("UNTIL", out var u))
        {
            var ud = u.TrimEnd('Z');
            until = ud.Length >= 15
                ? DateTime.ParseExact(ud[..15], "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)
                : DateTime.ParseExact(ud[..8], "yyyyMMdd", CultureInfo.InvariantCulture).AddDays(1).AddTicks(-1);
            if (u.EndsWith("Z")) until = until.Value.ToLocalTime();
        }
        var byDay = r.TryGetValue("BYDAY", out var bd) ? bd.Split(',') : Array.Empty<string>();
        var byMonthDay = r.TryGetValue("BYMONTHDAY", out var bm) ? bm.Split(',').Select(int.Parse).ToArray() : Array.Empty<int>();

        int emitted = 0;
        bool Done(DateTime d) => (until != null && d > until) || (count != null && emitted >= count) || d > hi;

        var start = e.Start;
        var time = start.TimeOfDay;
        switch (freq)
        {
            case "DAILY":
                for (var d = start; !Done(d); d = d.AddDays(interval))
                {
                    if (byDay.Length > 0 && !byDay.Any(x => Days.TryGetValue(x[^2..], out var w) && w == d.DayOfWeek)) continue;
                    emitted++;
                    yield return d;
                }
                break;

            case "WEEKLY":
            {
                var days = byDay.Select(x => Days.TryGetValue(x[^2..], out var w) ? (DayOfWeek?)w : null)
                    .Where(x => x != null).Select(x => x!.Value).ToList();
                if (days.Count == 0) days.Add(start.DayOfWeek);
                // semanas que empiezan en lunes (WKST=MO, lo normal en Outlook)
                var week = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                for (int k = 0; k < 2000; k++, week = week.AddDays(7 * interval))
                {
                    foreach (var dow in days.OrderBy(x => ((int)x + 6) % 7))
                    {
                        var d = week.AddDays(((int)dow + 6) % 7) + time;
                        if (d < start) continue;
                        if (Done(d)) yield break;
                        emitted++;
                        yield return d;
                    }
                }
                break;
            }

            case "MONTHLY":
            {
                var month = new DateTime(start.Year, start.Month, 1);
                for (int k = 0; k < 600; k++, month = month.AddMonths(interval))
                {
                    var candidates = new List<DateTime>();
                    if (byDay.Length > 0)
                    {
                        foreach (var x in byDay)
                        {
                            if (!Days.TryGetValue(x[^2..], out var w)) continue;
                            var n = x.Length > 2 && int.TryParse(x[..^2], out var nn) ? nn : 1;
                            var day = InMonth(DateOnly.FromDateTime(month), n, w);
                            candidates.Add(day.ToDateTime(TimeOnly.MinValue) + time);
                        }
                    }
                    else
                    {
                        var days = byMonthDay.Length > 0 ? byMonthDay : new[] { start.Day };
                        foreach (var md in days)
                        {
                            var dim = DateTime.DaysInMonth(month.Year, month.Month);
                            var dd = md < 0 ? dim + md + 1 : md;
                            if (dd >= 1 && dd <= dim) candidates.Add(new DateTime(month.Year, month.Month, dd) + time);
                        }
                    }
                    foreach (var d in candidates.OrderBy(x => x))
                    {
                        if (d < start) continue;
                        if (Done(d)) yield break;
                        emitted++;
                        yield return d;
                    }
                }
                break;
            }

            case "YEARLY":
                for (int k = 0; k < 200; k++)
                {
                    var d = start.AddYears(k * interval);
                    if (Done(d)) yield break;
                    emitted++;
                    yield return d;
                }
                break;

            default:
                yield return start;
                break;
        }
    }

    // la n-ésima vez que cae ese día en el mes; -1 = la última (de RecurrenceRules de Cronos)
    static DateOnly InMonth(DateOnly month, int n, DayOfWeek dow)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        if (n < 0)
        {
            var last = first.AddMonths(1).AddDays(-1);
            while (last.DayOfWeek != dow) last = last.AddDays(-1);
            return last;
        }
        var d = first;
        while (d.DayOfWeek != dow) d = d.AddDays(1);
        return d.AddDays(7 * (Math.Clamp(n, 1, 5) - 1));
    }
}
