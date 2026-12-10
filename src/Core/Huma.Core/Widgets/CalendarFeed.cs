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
    public DateTime Start, End;
    public bool AllDay;
    public string? Rule;
    public HashSet<DateTime> Except = new();
    /// <summary>This one replaces the occurrence of its <see cref="Uid"/> that started then.</summary>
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
    private static readonly HttpClient Http = MakeClient();
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30), Retry = TimeSpan.FromMinutes(5);
    private const int MostBytes = 8 * 1024 * 1024;

    private sealed class Slot
    {
        public List<CalendarEvent>? Events;
        public DateTime At, Tried;
        public bool Fetching, Failed;
    }

    private static readonly Dictionary<string, Slot> Slots = new();

    private static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MostBytes }; // also when the size isn't said up front
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HUMA-Desktop");
        return http;
    }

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
                        if (e.End <= e.Start) e.End = e.AllDay ? e.Start.AddDays(1) : e.Start;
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
                case "SUMMARY": e.Title = Unescape(value); break;
                case "LOCATION": e.Location = Unescape(value) is { Length: > 0 } where ? where : null; break;
                case "STATUS": cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "RRULE": e.Rule = value; break;
                case "DTSTART":
                    if (When(value, parameters) is { } start)
                    {
                        e.Start = start.Time;
                        e.AllDay = start.Date;
                    }
                    break;
                case "DTEND":
                    if (When(value, parameters) is { } end) e.End = end.Time;
                    break;
                case "DURATION":
                    if (Duration(value) is { } length && e.Start != default) e.End = e.Start + length;
                    break;
                case "EXDATE":
                    foreach (var one in value.Split(','))
                        if (When(one, parameters) is { } except) e.Except.Add(except.Time);
                    break;
                case "RECURRENCE-ID":
                    if (When(value, parameters) is { } replaces) e.ReplacesStart = replaces.Time;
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

    /// <summary>
    /// A date or time in local time: "20261209" (a date), "20261209T140000Z" (UTC),
    /// "20261209T140000" with TZID=… (that zone's) or without (the computer's).
    /// </summary>
    internal static (DateTime Time, bool Date)? When(string value, string parameters)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return (date, true);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(utc ? value[..^1] : value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        if (utc) return (DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime(), false);
        if (Parameter(parameters, "TZID") is { } zoneId && Zone(zoneId) is { } zone)
        {
            try
            {
                return (TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local), false);
            }
            catch (ArgumentException)
            {
                // A time that zone skips (the clocks going forward): taken as the computer's.
            }
        }
        return (DateTime.SpecifyKind(time, DateTimeKind.Local), false);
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
        value = value.Trim();
        var negative = value.StartsWith('-');
        value = value.TrimStart('+', '-');
        if (!value.StartsWith('P')) return null;
        var total = TimeSpan.Zero;
        var number = 0;
        var inTime = false;
        foreach (var c in value[1..])
        {
            if (char.IsAsciiDigit(c)) number = number * 10 + (c - '0');
            else
            {
                switch (c)
                {
                    case 'T': inTime = true; break;
                    case 'W': total += TimeSpan.FromDays(7 * number); break;
                    case 'D': total += TimeSpan.FromDays(number); break;
                    case 'H' when inTime: total += TimeSpan.FromHours(number); break;
                    case 'M' when inTime: total += TimeSpan.FromMinutes(number); break;
                    case 'S' when inTime: total += TimeSpan.FromSeconds(number); break;
                    default: return null;
                }
                number = 0;
            }
        }
        return negative ? -total : total;
    }

    // ------------------------------------------------------------ when events happen

    /// <summary>Every occurrence that's on between <paramref name="from"/> and <paramref name="to"/> (local), soonest first.</summary>
    internal static List<CalendarOccurrence> Between(IEnumerable<CalendarEvent> events, DateTime from, DateTime to)
    {
        var list = events as IReadOnlyCollection<CalendarEvent> ?? events.ToList();
        // Occurrences moved or changed elsewhere in the file: their own event shows them, not the rule.
        var replaced = list.Where(e => e.ReplacesStart is not null).Select(e => (e.Uid, e.ReplacesStart!.Value)).ToHashSet();
        var found = new List<CalendarOccurrence>();
        foreach (var e in list)
        {
            var length = e.End - e.Start;
            foreach (var start in Starts(e, to))
            {
                if (e.ReplacesStart is null && (e.Except.Contains(start) || replaced.Contains((e.Uid, start)))) continue;
                var end = start + length;
                if (end <= from || start >= to) continue;
                found.Add(new CalendarOccurrence(start, end, e.AllDay, e.Title.Length > 0 ? e.Title : "—", e.Location));
            }
        }
        return found.OrderBy(o => o.Start).ThenBy(o => !o.AllDay).ThenBy(o => o.Title, StringComparer.CurrentCulture).ToList();
    }

    private static readonly string[] DayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    /// <summary>When <paramref name="e"/> starts, up to <paramref name="until"/>: once, or as its rule repeats it.</summary>
    internal static IEnumerable<DateTime> Starts(CalendarEvent e, DateTime until)
    {
        if (e.Rule is null || e.ReplacesStart is not null)
        {
            yield return e.Start;
            yield break;
        }
        var rule = e.Rule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].ToUpperInvariant());
        var frequency = rule.GetValueOrDefault("FREQ");
        var interval = int.TryParse(rule.GetValueOrDefault("INTERVAL"), out var n) && n > 0 ? n : 1;
        int? count = int.TryParse(rule.GetValueOrDefault("COUNT"), out var c) && c > 0 ? c : null;
        // A date as the end takes in all of that day.
        var last = rule.GetValueOrDefault("UNTIL") is { } u && When(u, "") is { } untilTime ? (untilTime.Date ? untilTime.Time.AddDays(1).AddTicks(-1) : untilTime.Time) : DateTime.MaxValue;
        if (until < last) last = until;
        var days = rule.GetValueOrDefault("BYDAY")?.Split(',') ?? Array.Empty<string>();
        var monthDays = rule.GetValueOrDefault("BYMONTHDAY")?.Split(',').Select(d => int.TryParse(d, out var v) ? v : 0).Where(v => v != 0).ToArray() ?? Array.Empty<int>();
        var time = e.Start.TimeOfDay;
        var given = 0;
        // Enough steps for years of daily events, never forever.
        for (var step = 0; step < 20000; step++)
        {
            IEnumerable<DateTime> inStep;
            switch (frequency)
            {
                case "DAILY":
                    inStep = new[] { e.Start.AddDays((double)step * interval) };
                    break;
                case "WEEKLY":
                    {
                        var weekStart = e.Start.Date.AddDays(-(((int)e.Start.DayOfWeek + 6) % 7) + 7.0 * step * interval); // its Monday
                        inStep = days.Length == 0
                            ? new[] { e.Start.AddDays(7.0 * step * interval) }
                            : days.Select(d => Array.IndexOf(DayCodes, d.Length >= 2 ? d[^2..] : d)).Where(i => i >= 0)
                                .Select(i => weekStart.AddDays((i + 6) % 7) + time).OrderBy(d => d);
                        break;
                    }
                case "MONTHLY":
                    {
                        var month = new DateTime(e.Start.Year, e.Start.Month, 1).AddMonths(step * interval);
                        if (days.Length > 0) inStep = days.Select(d => NthWeekday(month, d)).OfType<DateTime>().Select(d => d + time).OrderBy(d => d);
                        else
                        {
                            var wanted = monthDays.Length > 0 ? monthDays : new[] { e.Start.Day };
                            inStep = wanted.Select(d => DayOfMonth(month, d)).OfType<DateTime>().Select(d => d + time).OrderBy(d => d);
                        }
                        break;
                    }
                case "YEARLY":
                    {
                        var year = e.Start.Year + step * interval;
                        inStep = DateTime.DaysInMonth(year, e.Start.Month) >= e.Start.Day
                            ? new[] { new DateTime(year, e.Start.Month, e.Start.Day) + time }
                            : Array.Empty<DateTime>(); // the 29th of February, in other years
                        break;
                    }
                default:
                    yield return e.Start; // a rule not read: the first time only
                    yield break;
            }
            var any = false;
            foreach (var start in inStep)
            {
                any = true;
                if (start < e.Start) continue;
                if (start > last) yield break;
                yield return start;
                if (count is { } most && ++given >= most) yield break;
            }
            if (!any && step > 0 && frequency is not ("MONTHLY" or "YEARLY")) yield break;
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
