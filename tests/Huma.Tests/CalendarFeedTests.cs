using Huma.Core.Widgets;

namespace Huma.Tests;

public class CalendarFeedTests
{
    private static string Ics(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Join("", events.Select(e => "BEGIN:VEVENT\r\n" + e.Replace("\n", "\r\n") + "\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    private static List<string> Shown(string ics, DateTime from, int days) =>
        CalendarFeed.Between(CalendarFeed.Parse(ics), from, from.AddDays(days)).Select(o => $"{o.Start:yyyy-MM-dd HH:mm} {o.Title}").ToList();

    [Fact]
    public void Events_read_with_folded_lines_escapes_all_day_ones_and_alarms_left_aside()
    {
        var ics = Ics(
            "UID:1\nSUMMARY:Team meeting\\, weekly\nLOCATION:Room 4\nDTSTART:20261209T140000\nDTEND:20261209T150000\nBEGIN:VALARM\nSUMMARY:Alarm text\nEND:VALARM",
            "UID:2\nSUMMARY:A long\n  title folded\nDTSTART;VALUE=DATE:20261210\nDTEND;VALUE=DATE:20261211",
            "UID:3\nSUMMARY:Cancelled\nSTATUS:CANCELLED\nDTSTART:20261209T100000",
            "UID:4\nSUMMARY:With a length\nDTSTART:20261211T090000\nDURATION:PT1H30M");
        var events = CalendarFeed.Parse(ics);
        Assert.Equal(new[] { "Team meeting, weekly", "A long title folded", "With a length" }, events.Select(e => e.Title));
        Assert.Equal("Room 4", events[0].Location);
        Assert.True(events[1].AllDay);
        Assert.Equal(new DateTime(2026, 12, 11), events[1].End);
        Assert.Equal(new DateTime(2026, 12, 11, 10, 30, 0), events[2].End);
    }

    [Fact]
    public void Times_in_UTC_and_in_a_zone_come_to_local_time()
    {
        var utc = CalendarFeed.When("20260701T120000Z", "")!.Value.Time;
        Assert.Equal(new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc).ToLocalTime(), utc);
        var tokyo = CalendarFeed.When("20260701T210000", "TZID=Asia/Tokyo")!.Value.Time;
        Assert.Equal(new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc).ToLocalTime(), tokyo);
        Assert.Null(CalendarFeed.When("tomorrow", ""));
    }

    [Fact]
    public void A_weekly_rule_on_some_days_with_an_exception_and_a_moved_occurrence()
    {
        var ics = Ics(
            "UID:w\nSUMMARY:Gym\nDTSTART:20261130T070000\nDTEND:20261130T080000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nEXDATE:20261204T070000",
            "UID:w\nSUMMARY:Gym (later)\nRECURRENCE-ID:20261207T070000\nDTSTART:20261207T180000\nDTEND:20261207T190000");
        Assert.Equal(new[] { "2026-12-02 07:00 Gym", "2026-12-07 18:00 Gym (later)", "2026-12-09 07:00 Gym", "2026-12-11 07:00 Gym" },
            Shown(ics, new DateTime(2026, 12, 1), 11));
    }

    [Fact]
    public void Daily_monthly_and_yearly_rules_with_counts_and_ends()
    {
        var ics = Ics(
            "UID:d\nSUMMARY:Pills\nDTSTART:20261208T090000\nRRULE:FREQ=DAILY;INTERVAL=2;COUNT=3",
            "UID:m\nSUMMARY:Review\nDTSTART:20260101T100000\nRRULE:FREQ=MONTHLY;BYDAY=2TU",
            "UID:l\nSUMMARY:Rent\nDTSTART:20260131T080000\nRRULE:FREQ=MONTHLY;BYMONTHDAY=-1;UNTIL=20261231",
            "UID:y\nSUMMARY:Birthday\nDTSTART;VALUE=DATE:19900214\nRRULE:FREQ=YEARLY");
        Assert.Equal(new[] { "2026-12-08 09:00 Pills", "2026-12-08 10:00 Review", "2026-12-10 09:00 Pills", "2026-12-12 09:00 Pills", "2026-12-31 08:00 Rent" },
            Shown(ics, new DateTime(2026, 12, 1), 31));
        Assert.Equal(new[] { "2027-02-09 10:00 Review", "2027-02-14 00:00 Birthday" }, Shown(ics, new DateTime(2027, 2, 1), 28));
    }

    [Theory]
    [InlineData("webcal://example.com/cal.ics", "https://example.com/cal.ics")]
    [InlineData(" https://example.com/x.ics ", "https://example.com/x.ics")]
    public void Webcal_addresses_are_read_over_https(string given, string read) => Assert.Equal(read, CalendarFeed.Address(given));

    [Fact]
    public void Only_web_addresses_and_files_that_are_there_are_read()
    {
        Assert.True(CalendarFeed.Readable("webcal://example.com/c.ics"));
        Assert.False(CalendarFeed.Readable("ftp://example.com/c.ics"));
        Assert.False(CalendarFeed.Readable("calendar"));
        Assert.False(CalendarFeed.Readable(@"C:\nowhere\none.ics"));
    }
}
