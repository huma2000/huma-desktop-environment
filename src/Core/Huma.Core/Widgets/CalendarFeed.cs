using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;

namespace Huma.Core.Widgets;

/// <summary>An event as the calendar file has it (a repeating one once, with its rule).</summary>
internal sealed class CalendarEvent
{
    public string Uid = "";
    public string Title = "";
    public string? Location;
    /// <summary>When it starts and ends, in local time.</summary>
    public DateTime Start, End;
    /// <summary>
    /// Its start as the clocks of its own <see cref="Zone"/> show it (UTC's, a TZID's, or the computer's
    /// for one given without either, and for dates): a rule repeats it there, as iCalendar says.
    /// </summary>
    public DateTime ZoneStart;
    public TimeZoneInfo Zone = TimeZoneInfo.Local;
    public bool AllDay;
    public string? Rule;
    /// <summary>Occurrences left out, by when they'd start (UTC).</summary>
    public HashSet<DateTime> Except = new();
    /// <summary>This one replaces the occurrence of its <see cref="Uid"/> that started then (UTC).</summary>
    public DateTime? ReplacesStart;
}

/// <summary>One time an event happens, in local time.</summary>
internal sealed record CalendarOccurrence(DateTime Start, DateTime End, bool AllDay, string Title, string? Location);

/// <summary>
/// Calendars in iCalendar form (.ics), as Google Calendar, Outlook and iCloud publish them: read
/// from their address (or a file) every half hour, never sent anywhere. What's read is the events,
/// with the repeat rules people use (daily, weekly on some days, monthly, yearly; until, count,
/// exceptions and moved occurrences).
/// </summary>
internal static class CalendarFeed
{
    private static readonly HttpClient Http = NetworkAccess.Client(NetworkUse.Calendar, TimeSpan.FromSeconds(30), MostBytes); // also when the size isn't said up front
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30), Retry = TimeSpan.FromMinutes(5);
    private const int MostBytes = 8 * 1024 * 1024, MostText = 500, MostFound = 50_000, MostInStep = 64, MostInterval = 10_000;
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(2);

    private sealed class Slot
    {
        public List<CalendarEvent>? Events;
        public DateTime At, Tried;
        public bool Fetching, Failed;
    }

    private static readonly Dictionary<string, Slot> Slots = new();

    /// <summary>webcal:// is https:// (as calendar apps take it).</summary>
    internal static string Address(string url) =>
        url.Trim().StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) ? "https://" + url.Trim()[9..] : url.Trim();

    /// <summary>An address HUMA will read: https (or http) or webcal, or a file that's there.</summary>
    internal static bool Readable(string text)
    {
        var address = Address(text);
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") return true;
        return Path.IsPathFullyQualified(address) && File.Exists(address);
    }

    /// <summary>Whether it's read over plain http from another computer: anyone on the way sees the address, and can change what comes.</summary>
    internal static bool Plain(string text) =>
        Uri.TryCreate(Address(text), UriKind.Absolute, out var uri) && uri.Scheme == "http" && !uri.IsLoopback;

    /// <summary>The events last read from <paramref name="url"/>, reading them again when half an hour old.</summary>
    public static (List<CalendarEvent>? Events, bool Failed) Look(string url, Action read)
    {
        if (!Slots.TryGetValue(url, out var slot)) Slots[url] = slot = new Slot();
        var now = DateTime.UtcNow;
        var stale = slot.Events is null || now - slot.At > Fresh;
        if (stale && !slot.Fetching && (!slot.Failed || now - slot.Tried > Retry)) Fetch(url, slot, read);
        return (slot.Events, slot.Failed);
    }

    private static async void Fetch(string url, Slot slot, Action read)
    {
        slot.Fetching = true;
        slot.Tried = DateTime.UtcNow;
        try
        {
            var address = Address(url);
            string text;
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            {
                using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MostBytes) throw new InvalidDataException("too large");
                text = await response.Content.ReadAsStringAsync();
            }
            else text = await Task.Run(() => new FileInfo(address).Length > MostBytes ? throw new InvalidDataException("too large") : File.ReadAllText(address));
            slot.Events = await Task.Run(() => Parse(text));
            slot.At = DateTime.UtcNow;
            slot.Failed = false;
        }
        catch (Exception ex)
        {
            slot.Failed = true;
            Log.Error("The calendar couldn't be read: " + ex.GetType().Name); // not its address: it's the user's secret
        }
        finally
        {
            slot.Fetching = false;
        }
        try
        {
            read();
        }
        catch (Exception ex)
        {
            Log.Error("A calendar widget failed updating", ex);
        }
    }

    // ------------------------------------------------------------ reading .ics

    /// <summary>The events of an iCalendar text (cancelled ones left out).</summary>
    internal static List<CalendarEvent> Parse(string text)
    {
        var events = new List<CalendarEvent>();
        CalendarEvent? e = null;
        var cancelled = false;
        var depth = 0; // inside something an event holds (an alarm): its lines aren't the event's
        foreach (var line in Unfold(text))
        {
            var colon = ColonOf(line);
            if (colon < 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var semi = head.IndexOf(';');
            var name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
            var parameters = semi < 0 ? "" : head[(semi + 1)..];
            if (name == "BEGIN")
            {
                if (value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase) && e is null)
                {
                    e = new CalendarEvent();
                    cancelled = false;
                }
                else if (e is not null) depth++;
                continue;
            }
            if (name == "END")
            {
                if (e is not null && depth > 0) depth--;
                else if (e is not null && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (!cancelled && e.Start != default)
                    {
                        if (e.End <= e.Start) e.End = e.AllDay ? Plus(e.Start, TimeSpan.FromDays(1)) : e.Start;
                        events.Add(e);
                    }
                    e = null;
                }
                continue;
            }
            if (e is null || depth > 0) continue;
            switch (name)
            {
                case "UID": e.Uid = value; break;
                case "SUMMARY": e.Title = Short(Unescape(value)); break;
                case "LOCATION": e.Location = Short(Unescape(value)) is { Length: > 0 } where ? where : null; break;
                case "STATUS": cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "RRULE": e.Rule = value; break;
                case "DTSTART":
                    if (WhenIn(value, parameters) is { } start)
                    {
                        e.ZoneStart = start.Wall;
                        e.Zone = start.Zone;
                        e.Start = Local(start.Wall, start.Zone);
                        e.AllDay = start.Date;
                    }
                    break;
                case "DTEND":
                    if (When(value, parameters) is { } end) e.End = end.Time;
                    break;
                case "DURATION":
                    if (Duration(value) is { } length && e.Start != default) e.End = Plus(e.Start, length);
                    break;
                case "EXDATE":
                    foreach (var one in value.Split(','))
                        if (WhenIn(one, parameters) is { } except && Utc(except.Wall, except.Zone) is { } at) e.Except.Add(at);
                    break;
                case "RECURRENCE-ID":
                    if (WhenIn(value, parameters) is { } replaces) e.ReplacesStart = Utc(replaces.Wall, replaces.Zone);
                    break;
            }
        }
        return events;
    }

    /// <summary>Long lines are folded: a line starting with a space or a tab goes on the one before.</summary>
    private static IEnumerable<string> Unfold(string text)
    {
        var current = new StringBuilder();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                current.Append(line, 1, line.Length - 1);
                continue;
            }
            if (current.Length > 0) yield return current.ToString();
            current.Clear().Append(line);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    /// <summary>The colon after the name and its parameters (a quoted parameter may hold one).</summary>
    private static int ColonOf(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    private static string Unescape(string value) =>
        value.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    /// <summary>No more of a title or a place than anyone reads (a calendar is someone else's file).</summary>
    private static string Short(string text) => text.Length <= MostText ? text : text[..MostText] + "…";

    /// <summary>A time later (or earlier), kept within the dates there are.</summary>
    private static DateTime Plus(DateTime time, TimeSpan length) =>
        length > DateTime.MaxValue - time ? DateTime.MaxValue : length < DateTime.MinValue - time ? DateTime.MinValue : time + length;

    /// <summary>
    /// A date or time in local time: "20261209" (a date), "20261209T140000Z" (UTC),
    /// "20261209T140000" with TZID=… (that zone's) or without (the computer's).
    /// </summary>
    internal static (DateTime Time, bool Date)? When(string value, string parameters) =>
        WhenIn(value, parameters) is { } when ? (when.Date ? when.Wall : Local(when.Wall, when.Zone), when.Date) : null;

    /// <summary>A date or time as its own clocks show it, and whose clocks: UTC's, a TZID's, or the computer's.</summary>
    private static (DateTime Wall, TimeZoneInfo Zone, bool Date)? WhenIn(string value, string parameters)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return (date, TimeZoneInfo.Local, true);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(utc ? value[..^1] : value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        if (utc) return (time, TimeZoneInfo.Utc, false);
        if (Parameter(parameters, "TZID") is { } zoneId && Zone(zoneId) is { } zone) return (time, zone, false);
        return (time, TimeZoneInfo.Local, false);
    }

    /// <summary>A time on <paramref name="zone"/>'s clocks as UTC; null past the dates there are. One the clocks skip counts as an hour later.</summary>
    private static DateTime? Utc(DateTime wall, TimeZoneInfo zone)
    {
        try
        {
            wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(wall, zone);
        }
        catch (ArgumentException) { return null; } // out of range as well
    }

    /// <summary>A time on <paramref name="zone"/>'s clocks on this computer's.</summary>
    private static DateTime Local(DateTime wall, TimeZoneInfo zone)
    {
        if (zone == TimeZoneInfo.Local) return DateTime.SpecifyKind(wall, DateTimeKind.Local);
        return Utc(wall, zone) is { } at ? TimeZoneInfo.ConvertTimeFromUtc(at, TimeZoneInfo.Local) : DateTime.SpecifyKind(wall, DateTimeKind.Local);
    }

    /// <summary>A time on one zone's clocks on another's (an end given in UTC, for a rule repeated in a TZID).</summary>
    private static DateTime OnClocks(DateTime wall, TimeZoneInfo from, TimeZoneInfo to)
    {
        if (from == to) return wall;
        return Utc(wall, from) is { } at ? DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(at, to), DateTimeKind.Unspecified) : wall;
    }

    /// <summary>A time on this computer's clocks on <paramref name="zone"/>'s (the dates there are kept to).</summary>
    private static DateTime InZone(DateTime local, TimeZoneInfo zone)
    {
        if (zone == TimeZoneInfo.Local) return local;
        try
        {
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local, zone), DateTimeKind.Unspecified);
        }
        catch (ArgumentException) { return local; } // at the ends of time, or skipped here: near enough for a bound
    }

    private static string? Parameter(string parameters, string name)
    {
        foreach (var part in parameters.Split(';'))
        {
            var eq = part.IndexOf('=');
            if (eq > 0 && part[..eq].Equals(name, StringComparison.OrdinalIgnoreCase)) return part[(eq + 1)..].Trim('"');
        }
        return null;
    }

    private static TimeZoneInfo? Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id); // Windows' names and IANA's ("Europe/Madrid") alike
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Outlook writes Windows' names, sometimes with quotes or extra words: those that don't match are the computer's.
            return null;
        }
    }

    /// <summary>"PT1H30M", "P1D", "P1W": an event's length.</summary>
    internal static TimeSpan? Duration(string value)
    {
        try { return ReadDuration(value); }
        catch (OverflowException) { return null; } // longer than time goes
    }

    private static TimeSpan? ReadDuration(string value)
    {
        value = value.Trim();
        var negative = value.StartsWith('-');
        value = value.TrimStart('+', '-');
        if (!value.StartsWith('P')) return null;
        var total = TimeSpan.Zero;
        var number = 0L;
        var inTime = false;
        foreach (var c in value[1..])
        {
            if (char.IsAsciiDigit(c)) number = checked(number * 10 + (c - '0'));
            else
            {
                switch (c)
                {
                    case 'T': inTime = true; break;
                    case 'W': total += TimeSpan.FromDays(7.0 * number); break;
                    case 'D': total += TimeSpan.FromDays((double)number); break;
                    case 'H' when inTime: total += TimeSpan.FromHours((double)number); break;
                    case 'M' when inTime: total += TimeSpan.FromMinutes((double)number); break;
                    case 'S' when inTime: total += TimeSpan.FromSeconds((double)number); break;
                    default: return null;
                }
                number = 0;
            }
        }
        return negative ? -total : total;
    }

    // ------------------------------------------------------------ when events happen

    /// <summary>
    /// Every occurrence that's on between <paramref name="from"/> and <paramref name="to"/> (local), soonest
    /// first. A calendar made to take forever gets a couple of seconds, and shows what was found by then.
    /// </summary>
    internal static List<CalendarOccurrence> Between(IEnumerable<CalendarEvent> events, DateTime from, DateTime to)
    {
        var list = events as IReadOnlyCollection<CalendarEvent> ?? events.ToList();
        // Occurrences moved or changed elsewhere in the file: their own event shows them, not the rule.
        var replaced = list.Where(e => e.ReplacesStart is not null).Select(e => (e.Uid, e.ReplacesStart!.Value)).ToHashSet();
        var found = new List<CalendarOccurrence>();
        var taken = System.Diagnostics.Stopwatch.StartNew();
        foreach (var e in list)
        {
            if (taken.Elapsed > MostTime || found.Count >= MostFound)
            {
                Log.Error("The calendar has too much to work out; some of its events aren't shown");
                break;
            }
            var length = e.End - e.Start;
            // Repeated on the event's own clocks; left out and moved ones matched by the moment; shown on the computer's.
            foreach (var inZone in Starts(e, InZone(Plus(from, -length), e.Zone), InZone(to, e.Zone)))
            {
                var at = Utc(inZone, e.Zone);
                if (at is null) continue;
                if (e.ReplacesStart is null && (e.Except.Contains(at.Value) || replaced.Contains((e.Uid, at.Value)))) continue;
                var start = Local(inZone, e.Zone);
                var end = Plus(start, length);
                if (end <= from || start >= to) continue;
                found.Add(new CalendarOccurrence(start, end, e.AllDay, e.Title.Length > 0 ? e.Title : "—", e.Location));
            }
        }
        return found.OrderBy(o => o.Start).ThenBy(o => !o.AllDay).ThenBy(o => o.Title, StringComparer.CurrentCulture).ToList();
    }

    private static readonly string[] DayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    /// <summary>
    /// When <paramref name="e"/> starts, up to <paramref name="until"/>: once, or as its rule repeats it.
    /// Those before <paramref name="since"/> may be left out (a rule with a count has to go through them).
    /// </summary>
    private static IEnumerable<DateTime> Starts(CalendarEvent e, DateTime since, DateTime until)
    {
        var origin = e.ZoneStart; // on the event's own clocks, as everything here
        if (e.Rule is null || e.ReplacesStart is not null)
        {
            yield return origin;
            yield break;
        }
        var rule = e.Rule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].ToUpperInvariant());
        var frequency = rule.GetValueOrDefault("FREQ");
        var interval = int.TryParse(rule.GetValueOrDefault("INTERVAL"), out var n) && n > 0 ? Math.Min(n, MostInterval) : 1;
        int? count = int.TryParse(rule.GetValueOrDefault("COUNT"), out var c) && c > 0 ? c : null;
        // A date as the end takes in all of that day.
        var last = rule.GetValueOrDefault("UNTIL") is { } u && WhenIn(u, "") is { } untilTime
            ? (untilTime.Date ? Plus(untilTime.Wall, TimeSpan.FromDays(1) - TimeSpan.FromTicks(1)) : OnClocks(untilTime.Wall, untilTime.Zone, e.Zone))
            : DateTime.MaxValue;
        if (until < last) last = until;
        var days = rule.GetValueOrDefault("BYDAY")?.Split(',').Distinct().Take(MostInStep).ToArray() ?? Array.Empty<string>();
        var monthDays = rule.GetValueOrDefault("BYMONTHDAY")?.Split(',').Select(d => int.TryParse(d, out var v) ? v : 0).Where(v => v != 0).Distinct().Take(MostInStep).ToArray() ?? Array.Empty<int>();
        if (frequency is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY"))
        {
            yield return origin; // a rule not read: the first time only
            yield break;
        }
        // Straight to the steps that matter, one early to be sure; with a count they're all gone through.
        var first = 0;
        if (count is null && since > origin)
            first = Math.Max(0, (frequency switch
            {
                "DAILY" => (int)(since - origin).TotalDays,
                "WEEKLY" => (int)(since - origin).TotalDays / 7,
                "MONTHLY" => (since.Year - origin.Year) * 12 + since.Month - origin.Month,
                _ => since.Year - origin.Year,
            }) / interval - 1);
        var given = 0;
        // Enough steps for years of daily events, never forever.
        for (var step = first; step < first + 20000; step++)
        {
            if (Step(origin, frequency, step * (long)interval, days, monthDays) is not { } inStep || inStep.From > last) yield break;
            foreach (var start in inStep.Starts)
            {
                if (start < origin) continue;
                if (start > last) yield break;
                yield return start;
                if (count is { } most && ++given >= most) yield break;
            }
            if (inStep.Starts.Length == 0 && frequency is ("DAILY" or "WEEKLY")) yield break; // no day it can be on
        }
    }

    /// <summary>
    /// The starts in the day, week, month or year <paramref name="by"/> of them after the first one's,
    /// in order, and when that begins. Null past the last date there is.
    /// </summary>
    private static (DateTime From, DateTime[] Starts)? Step(DateTime start, string frequency, long by, string[] days, int[] monthDays)
    {
        var time = start.TimeOfDay;
        try
        {
            switch (frequency)
            {
                case "DAILY":
                    var day = start.AddDays(by);
                    return (day, new[] { day });
                case "WEEKLY":
                    if (days.Length == 0)
                    {
                        var week = start.AddDays(7.0 * by);
                        return (week, new[] { week });
                    }
                    var monday = start.Date.AddDays(7.0 * by - ((int)start.DayOfWeek + 6) % 7);
                    return (monday, days.Select(d => Array.IndexOf(DayCodes, d.Length >= 2 ? d[^2..] : d)).Where(i => i >= 0)
                        .Select(i => monday.AddDays((i + 6) % 7) + time).Distinct().Order().ToArray());
                case "MONTHLY":
                    var month = new DateTime(start.Year, start.Month, 1).AddMonths((int)by);
                    var on = days.Length > 0 ? days.Select(d => NthWeekday(month, d))
                        : (monthDays.Length > 0 ? monthDays : new[] { start.Day }).Select(d => DayOfMonth(month, d));
                    return (month, on.OfType<DateTime>().Select(d => d + time).Distinct().Order().ToArray());
                default:
                    var year = new DateTime((int)(start.Year + by), start.Month, 1);
                    return (year, DateTime.DaysInMonth(year.Year, year.Month) >= start.Day
                        ? new[] { year.AddDays(start.Day - 1) + time }
                        : Array.Empty<DateTime>()); // the 29th of February, in other years
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>"2TU": the month's second Tuesday; "-1FR": its last Friday; "MO": its first Monday (a monthly rule's).</summary>
    private static DateTime? NthWeekday(DateTime month, string code)
    {
        if (code.Length < 2) return null;
        var day = Array.IndexOf(DayCodes, code[^2..]);
        if (day < 0) return null;
        var nth = code.Length > 2 && int.TryParse(code[..^2], out var k) ? k : 1;
        if (nth > 0)
        {
            var first = month.AddDays((day - (int)month.DayOfWeek + 7) % 7);
            var at = first.AddDays(7 * (nth - 1));
            return at.Month == month.Month ? at : null;
        }
        var lastDay = month.AddMonths(1).AddDays(-1);
        var lastOne = lastDay.AddDays(-(((int)lastDay.DayOfWeek - day + 7) % 7));
        var back = lastOne.AddDays(7 * (nth + 1));
        return back.Month == month.Month ? back : null;
    }

    /// <summary>The month's <paramref name="day"/>th day (-1: its last); null if it hasn't one (the 31st of April).</summary>
    private static DateTime? DayOfMonth(DateTime month, int day)
    {
        var length = DateTime.DaysInMonth(month.Year, month.Month);
        var d = day > 0 ? day : length + day + 1;
        return d >= 1 && d <= length ? month.AddDays(d - 1) : null;
    }
}
