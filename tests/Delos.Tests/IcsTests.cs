using Delos.Calendar;
using Xunit;

namespace Delos.Tests;

public class IcsTests
{
    static string Cal(string events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:test\r\n" + events + "END:VCALENDAR\r\n";

    static string Ev(string uid, string summary, string extra) =>
        $"BEGIN:VEVENT\r\nUID:{uid}\r\nSUMMARY:{summary}\r\n{extra}END:VEVENT\r\n";

    [Fact]
    public void JuntaSimple()
    {
        var ics = Cal(Ev("1", "Revisión MES", "DTSTART:20261207T160000Z\r\nDTEND:20261207T170000Z\r\n"));
        var list = Ics.Expand(ics, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7), TimeZoneInfo.Utc);
        var m = Assert.Single(list);
        Assert.Equal("Revisión MES", m.Title);
        Assert.Equal(new DateTime(2026, 12, 7, 16, 0, 0), m.Start);
        Assert.Equal(60, m.Minutes);
    }

    [Fact]
    public void RepeticionSemanalConExcepcion()
    {
        var ics = Cal(Ev("2", "Daily", "DTSTART:20261201T150000Z\r\nDTEND:20261201T153000Z\r\nRRULE:FREQ=DAILY;COUNT=5\r\nEXDATE:20261203T150000Z\r\n"));
        var list = Ics.Expand(ics, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), TimeZoneInfo.Utc);
        // 5 repeticiones menos la del dia 3
        Assert.Equal(4, list.Count);
        Assert.DoesNotContain(list, m => m.Start.Day == 3);
    }

    [Fact]
    public void FueraDeRangoNoSale()
    {
        var ics = Cal(Ev("3", "Otra", "DTSTART:20261215T160000Z\r\nDTEND:20261215T170000Z\r\n"));
        Assert.Empty(Ics.Expand(ics, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8), TimeZoneInfo.Utc));
    }

    [Fact]
    public void EnlaceDeTeams()
    {
        var ics = Cal(Ev("4", "Con link", "DTSTART:20261207T160000Z\r\nDTEND:20261207T170000Z\r\nDESCRIPTION:Unirse https://teams.microsoft.com/l/meetup-join/abc123 ahora\r\n"));
        var m = Assert.Single(Ics.Expand(ics, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7), TimeZoneInfo.Utc));
        Assert.StartsWith("https://teams.microsoft.com/l/meetup-join/", m.JoinUrl);
    }
}
