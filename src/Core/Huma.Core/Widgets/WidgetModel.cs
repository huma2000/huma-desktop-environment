using System.Text.Json.Serialization;

namespace Huma.Core.Widgets;

/// <summary>What a widget shows: the ones Windows' taskbar has, the computer's load, and more.</summary>
public enum WidgetKind
{
    /// <summary>The time and date; a month calendar and other time zones when clicked.</summary>
    Clock,
    /// <summary>The sound's level; devices and each app's level when clicked.</summary>
    Volume,
    /// <summary>The connection; each adapter's use when clicked.</summary>
    Network,
    /// <summary>The battery's charge.</summary>
    Battery,
    /// <summary>How busy the processor is.</summary>
    Cpu,
    /// <summary>How much memory is in use.</summary>
    Memory,
    /// <summary>How full the chosen drives are; how busy the disks are when clicked.</summary>
    Disk,
    /// <summary>What's playing (Windows' media session): title, artist, cover, play/pause.</summary>
    NowPlaying,
    /// <summary>A note, typed in its flyout.</summary>
    Note,
    /// <summary>A countdown timer and a stopwatch.</summary>
    Timer,
    /// <summary>A folder's newest files, or the recently opened ones.</summary>
    Files,
    /// <summary>The weather at a place the user chooses (opt-in: nothing is asked until then).</summary>
    Weather,
    /// <summary>The coming events of a calendar the user subscribes to by its address (.ics).</summary>
    Calendar,
    /// <summary>Windows' virtual desktops: the one in use, switching, a new one.</summary>
    Desktops,
    /// <summary>The phone, through Windows' Phone Link: what's unread, its battery, its messages, calls and notifications.</summary>
    Phone,
}

/// <summary>One widget and its options, kept by whatever shows it (a dock, a garden, the desktop).</summary>
public sealed class WidgetSettings
{
    public WidgetKind Kind { get; set; }

    /// <summary>Calendar: the time is shown too.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Time { get; set; }

    /// <summary>Clock, and a calendar with the time: seconds shown.</summary>
    public bool Seconds { get; set; }

    /// <summary>Clock: the date under the time.</summary>
    public bool Date { get; set; } = true;

    /// <summary>Clock, and a calendar with the time: other places' times (Windows' time zone IDs), in the calendar and the tooltip.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? TimeZones { get; set; }

    /// <summary>Disk: the drive whose space is shown ("C:\"); null: Windows' drive.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Drive { get; set; }

    /// <summary>Disk: the drives shown, side by side; null: <see cref="Drive"/> alone.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Drives { get; set; }

    /// <summary>Disk: every drive that's there is shown, new ones as they're plugged in, but those in <see cref="DrivesLeftOut"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NewDrives { get; set; }

    /// <summary>Disk: the drives turned off while new ones show by themselves.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? DrivesLeftOut { get; set; }

    /// <summary>Processor: its flyout has a graph per core instead of the total's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cores { get; set; }

    /// <summary>Volume: no sound when it changes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Silent { get; set; }

    /// <summary>Volume: its flyout has every device with its level and apps, not only the one in use.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EveryDevice { get; set; }

    /// <summary>Now playing: no buttons beside the title on a dock.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoButtons { get; set; }

    /// <summary>Phone: its flyout says how many messages, calls and notifications there are, not what they say.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CountsOnly { get; set; }

    /// <summary>Desktops: not shown in small when pointed at.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoPreview { get; set; }

    /// <summary>Network: the speeds next to the icon (down and up).</summary>
    public bool Speeds { get; set; }

    /// <summary>Note: its text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    /// <summary>Timer: how long it counts down from, in seconds (5 minutes if unset).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TimerSeconds { get; set; }

    /// <summary>Timer: when a running countdown ends (UTC); kept, so it survives a restart.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? TimerEnds { get; set; }

    /// <summary>Timer: what's left of a paused countdown, in seconds.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TimerLeft { get; set; }

    /// <summary>Timer: when the running stopwatch (re)started (UTC).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? StopwatchSince { get; set; }

    /// <summary>Timer: the stopwatch's time before it last started, in seconds.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StopwatchBefore { get; set; }

    /// <summary>Files: the folder shown; null: the recently opened files.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; set; }

    /// <summary>Weather: the place's name, as chosen.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Place { get; set; }

    /// <summary>Weather: the place's latitude.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Latitude { get; set; }

    /// <summary>Weather: the place's longitude.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Longitude { get; set; }

    /// <summary>Weather: degrees Fahrenheit (and miles); null: as the region's units.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Fahrenheit { get; set; }

    /// <summary>Calendar, and the clock if asked: the calendar's address (an .ics link, often called its "secret" or "private" address).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalendarUrl { get; set; }

    public WidgetSettings Copy() => new()
    {
        Kind = Kind, Seconds = Seconds, Date = Date, TimeZones = TimeZones?.ToList(), Drive = Drive, Speeds = Speeds,
        Text = Text, TimerSeconds = TimerSeconds, TimerEnds = TimerEnds, TimerLeft = TimerLeft, StopwatchSince = StopwatchSince,
        StopwatchBefore = StopwatchBefore, Folder = Folder, Place = Place, Latitude = Latitude, Longitude = Longitude,
        Fahrenheit = Fahrenheit, CalendarUrl = CalendarUrl, Drives = Drives?.ToList(), NewDrives = NewDrives,
        DrivesLeftOut = DrivesLeftOut?.ToList(), NoPreview = NoPreview, Cores = Cores, CountsOnly = CountsOnly, Time = Time, Silent = Silent, EveryDevice = EveryDevice,
        NoButtons = NoButtons,
    };
}
