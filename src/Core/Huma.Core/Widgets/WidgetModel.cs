using System.Text.Json.Serialization;

namespace Huma.Core.Widgets;

/// <summary>What a widget shows: the ones Windows' taskbar has, and the computer's load.</summary>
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
    /// <summary>How busy the disks are, and how full each drive is.</summary>
    Disk,
}

/// <summary>One widget and its options, kept by whatever shows it (a dock, a garden, the desktop).</summary>
public sealed class WidgetSettings
{
    public WidgetKind Kind { get; set; }

    /// <summary>Clock: seconds shown.</summary>
    public bool Seconds { get; set; }

    /// <summary>Clock: the date under the time.</summary>
    public bool Date { get; set; } = true;

    /// <summary>Clock: other places' times (Windows' time zone IDs), in the calendar and the tooltip.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? TimeZones { get; set; }

    /// <summary>Disk: the drive whose space is shown ("C:\"); null: Windows' drive.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Drive { get; set; }

    /// <summary>Network: the speeds next to the icon (down and up).</summary>
    public bool Speeds { get; set; }

    public WidgetSettings Copy() => new()
    {
        Kind = Kind, Seconds = Seconds, Date = Date, TimeZones = TimeZones?.ToList(), Drive = Drive, Speeds = Speeds,
    };
}
