using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Huma.Core.Widgets;

/// <summary>The processor, memory or a drive: how much is in use, as a number and a bar; details when clicked.</summary>
internal sealed class MeterWidget : Widget
{
    private readonly TextBlock _value;
    private readonly (Border Track, Border Fill) _bar;

    public MeterWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        var label = FaceText();
        label.Opacity = 0.7;
        label.FontSize = Math.Max(8, FaceFont - 2);
        label.Text = settings.Kind switch
        {
            WidgetKind.Cpu => Loc.Get("WidgetCpuShort"),
            WidgetKind.Memory => Loc.Get("WidgetMemoryShort"),
            _ => DriveName,
        };
        _value = FaceText(bold: true);
        _bar = Bar(Math.Round(look.Size * 0.9), Math.Max(3, Math.Round(look.Size / 12)), look.Text, Dim(look.Text));
        _bar.Track.Margin = new Thickness(0, 2, 0, 0);
        SetFace(new StackPanel { Margin = new Thickness(2, 0, 2, 0), Children = { label, _value, _bar.Track } });
    }

    /// <summary>The CPU reading kept from the last tick, to show with this one's.</summary>
    private double? _cpuHeld;

    private string DriveName => (Settings.Drive ?? SystemReadings.SystemDrive).TrimEnd('\\');

    private static Brush Dim(Brush text)
    {
        var brush = text.Clone();
        brush.Opacity = 0.25;
        brush.Freeze();
        return brush;
    }

    protected override void Update()
    {
        switch (Settings.Kind)
        {
            case WidgetKind.Cpu:
                // Read every second (the details' graph keeps the minute), shown every other one as the
                // two seconds' average: each change redraws the dock, and a number that changes every
                // second costs more than all the dock's other work at rest.
                var cpu = SystemReadings.Cpu();
                if (_cpuHeld is not { } held)
                {
                    _cpuHeld = cpu;
                    if (_value.Text.Length > 0) break;
                }
                else
                {
                    _cpuHeld = null;
                    cpu = (held + cpu) / 2;
                }
                Show(cpu, Loc.Get("WidgetCpu") + ": " + SystemReadings.Percent(cpu));
                break;
            case WidgetKind.Memory:
                var memory = SystemReadings.Memory();
                Show(memory.LoadPercent / 100.0, Loc.Format("WidgetMemoryUse", SystemReadings.Size(memory.Used), SystemReadings.Size(memory.Total)));
                break;
            default:
                var drive = SystemReadings.Drives().FirstOrDefault(d => string.Equals(d.Name, Settings.Drive ?? SystemReadings.SystemDrive, StringComparison.OrdinalIgnoreCase));
                if (drive is null) Show(0, DriveName);
                else Show(drive.UsedShare, $"{DriveName} " + Loc.Format("WidgetDriveFree", SystemReadings.Size(drive.Free), SystemReadings.Size(drive.Total)));
                break;
        }
    }

    private void Show(double share, string tip)
    {
        _value.Text = SystemReadings.Percent(share);
        Fill(_bar, share);
        ToolTip = tip;
    }

    public override void AddOptions(ItemsControl menu)
    {
        if (Settings.Kind == WidgetKind.Disk)
        {
            var drives = new MenuItem { Header = Loc.Get("WidgetDrive") };
            var current = Settings.Drive ?? SystemReadings.SystemDrive;
            foreach (var drive in SystemReadings.Drives())
            {
                var name = drive.Name;
                var entry = new MenuItem
                {
                    Header = string.IsNullOrWhiteSpace(drive.Label) ? name.TrimEnd('\\') : $"{drive.Label} ({name.TrimEnd('\\')})",
                    IsCheckable = true, IsChecked = string.Equals(name, current, StringComparison.OrdinalIgnoreCase),
                };
                entry.Click += (_, _) =>
                {
                    Settings.Drive = string.Equals(name, SystemReadings.SystemDrive, StringComparison.OrdinalIgnoreCase) ? null : name;
                    Changed();
                };
                drives.Items.Add(entry);
            }
            menu.Items.Add(drives);
            menu.Items.Add(Entry(Loc.Get("WidgetStorageSettings"), () => Open("ms-settings:storagesense")));
        }
        else menu.Items.Add(Entry(Loc.Get("WidgetTaskManager"), () => Open("taskmgr.exe")));
    }

    // ------------------------------------------------------------ the flyout

    protected override FrameworkElement Details() => Settings.Kind switch
    {
        WidgetKind.Cpu => CpuDetails(),
        WidgetKind.Memory => MemoryDetails(),
        _ => DiskDetails(),
    };

    private FrameworkElement CpuDetails()
    {
        var panel = new StackPanel { Width = 280 };
        var value = Big();
        panel.Children.Add(Line(Loc.Get("WidgetCpu"), 0.7));
        panel.Children.Add(value);
        var graph = new Polyline { Stroke = Accent, StrokeThickness = 1.5 };
        const double width = 280, height = 64;
        panel.Children.Add(Rounded(new Border
        {
            Height = height, Width = width, Margin = new Thickness(0, 6, 0, 0), Background = FlyoutTrack,
            ClipToBounds = true, Child = new Canvas { Children = { graph } },
        }));
        if (ProcessorName() is { } name) panel.Children.Add(Line(name, 0.8));
        panel.Children.Add(Line(Loc.Format("WidgetProcessorCount", Environment.ProcessorCount), 0.8));
        var up = Line("", 0.8);
        panel.Children.Add(up);
        panel.Children.Add(Link(Loc.Get("WidgetTaskManager"), () => Launch.Open("taskmgr.exe")));
        WidgetTicker.Follow(panel, () =>
        {
            value.Text = SystemReadings.Percent(SystemReadings.Cpu());
            graph.Points = Graph(SystemReadings.CpuHistory, width, height);
            var time = TimeSpan.FromMilliseconds(Environment.TickCount64);
            up.Text = Loc.Format("WidgetUpTime", $"{(int)time.TotalDays}:{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}");
        });
        return panel;
    }

    /// <summary>The last minute as a line across the box, newest at the right.</summary>
    internal static PointCollection Graph(IReadOnlyList<double> samples, double width, double height)
    {
        var points = new PointCollection();
        var step = width / (SystemReadings.HistoryLength - 1);
        var start = SystemReadings.HistoryLength - samples.Count;
        for (var i = 0; i < samples.Count; i++)
            points.Add(new Point((start + i) * step, height - 1 - Math.Clamp(samples[i], 0, 1) * (height - 2)));
        return points;
    }

    private static string? ProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private FrameworkElement MemoryDetails()
    {
        var panel = new StackPanel { Width = 280 };
        var value = Big();
        var bar = Bar(280, 6, Accent, FlyoutTrack);
        var use = Line();
        var free = Line("", 0.8);
        var committed = Line("", 0.8);
        panel.Children.Add(Line(Loc.Get("WidgetMemory"), 0.7));
        panel.Children.Add(value);
        bar.Track.Margin = new Thickness(0, 4, 0, 6);
        panel.Children.Add(bar.Track);
        panel.Children.Add(use);
        panel.Children.Add(free);
        panel.Children.Add(committed);
        panel.Children.Add(Link(Loc.Get("WidgetTaskManager"), () => Launch.Open("taskmgr.exe")));
        WidgetTicker.Follow(panel, () =>
        {
            var m = SystemReadings.Memory();
            value.Text = m.LoadPercent + "%";
            Fill(bar, m.LoadPercent / 100.0);
            use.Text = Loc.Format("WidgetMemoryUse", SystemReadings.Size(m.Used), SystemReadings.Size(m.Total));
            free.Text = Loc.Format("WidgetMemoryAvailable", SystemReadings.Size(m.Available));
            committed.Text = Loc.Format("WidgetCommitted", SystemReadings.Size(m.CommitTotal), SystemReadings.Size(m.CommitLimit));
        });
        return panel;
    }

    private FrameworkElement DiskDetails()
    {
        var panel = new StackPanel { Width = 280 };
        var active = Big();
        var rates = Line("", 0.8);
        var drives = new StackPanel();
        panel.Children.Add(Line(Loc.Get("WidgetDiskActiveTitle"), 0.7));
        panel.Children.Add(active);
        panel.Children.Add(rates);
        panel.Children.Add(drives);
        panel.Children.Add(Link(Loc.Get("WidgetStorageSettings"), () => Launch.Open("ms-settings:storagesense")));
        WidgetTicker.Follow(panel, () =>
        {
            var disk = SystemReadings.Disk();
            active.Text = disk.Busy is { } busy ? SystemReadings.Percent(busy) : "–";
            rates.Text = disk.ReadPerSecond is { } read && disk.WritePerSecond is { } write
                ? Loc.Format("WidgetDiskRead", SystemReadings.Speed(read)) + "   " + Loc.Format("WidgetDiskWrite", SystemReadings.Speed(write))
                : "";
            drives.Children.Clear();
            foreach (var d in disk.Drives)
            {
                var name = d.Name.TrimEnd('\\');
                drives.Children.Add(Heading(string.IsNullOrWhiteSpace(d.Label) ? name : $"{d.Label} ({name})"));
                var bar = Bar(280, 6, d.UsedShare > 0.9 ? Theme.Brush(ThemeColor.Attention) : Accent, FlyoutTrack);
                Fill(bar, d.UsedShare);
                drives.Children.Add(bar.Track);
                drives.Children.Add(Line(Loc.Format("WidgetDriveFree", SystemReadings.Size(d.Free), SystemReadings.Size(d.Total)), 0.8));
            }
        });
        return panel;
    }
}
