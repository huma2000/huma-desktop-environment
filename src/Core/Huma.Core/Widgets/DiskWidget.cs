using System.Windows;
using System.Windows.Controls;

namespace Huma.Core.Widgets;

/// <summary>
/// How full drives are: one or several side by side, fixed and removable ones, and new ones as
/// they're plugged in if wanted. Clicked: every drive, and how busy the disks are.
/// </summary>
internal sealed class DiskWidget : Widget
{
    private readonly StackPanel _cells;
    private string? _shown;
    private List<(string Name, TextBlock Value, (Border Track, Border Fill) Bar)> _drives = new();

    public DiskWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _cells = new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical };
        SetFace(_cells);
    }

    /// <summary>
    /// The drives the settings ask for, of those there now: with new ones showing by themselves, all but
    /// those left out; else the chosen ones. A chosen drive that isn't plugged in doesn't show, unless it
    /// would leave nothing (then with no reading).
    /// </summary>
    internal static List<string> Shown(WidgetSettings settings, IEnumerable<string> there, string system)
    {
        var now = there.ToList();
        bool In(IEnumerable<string>? list, string name) => list?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
        var chosen = settings.Drives is { Count: > 0 } several ? several : [settings.Drive ?? system];
        var shown = settings.NewDrives ? now.Where(d => !In(settings.DrivesLeftOut, d)).ToList() : now.Where(d => In(chosen, d)).ToList();
        return shown.Count > 0 ? shown : [settings.NewDrives ? system : chosen[0]];
    }

    /// <summary>Shows a drive or stops (the last one stays: the widget would be empty).</summary>
    internal static void Turn(WidgetSettings settings, string drive, bool on, IEnumerable<string> there, string system)
    {
        var now = there.ToList();
        var shown = Shown(settings, now, system);
        if (!on && shown.Count == 1) return;
        if (settings.NewDrives)
        {
            var left = settings.DrivesLeftOut ??= new();
            left.RemoveAll(d => string.Equals(d, drive, StringComparison.OrdinalIgnoreCase));
            if (!on) left.Add(drive);
            return;
        }
        // Those chosen that aren't plugged in stay chosen.
        var chosen = (settings.Drives ?? [settings.Drive ?? system]).Union(shown, StringComparer.OrdinalIgnoreCase).ToList();
        chosen.RemoveAll(d => string.Equals(d, drive, StringComparison.OrdinalIgnoreCase));
        if (on) chosen.Add(drive);
        (settings.Drives, settings.Drive) = (chosen, null);
    }

    /// <summary>New drives show by themselves from now on, or don't; what's shown now stays shown.</summary>
    internal static void TurnNew(WidgetSettings settings, bool on, IEnumerable<string> there, string system)
    {
        var now = there.ToList();
        var shown = Shown(settings, now, system);
        if (on) settings.DrivesLeftOut = now.Except(shown, StringComparer.OrdinalIgnoreCase).ToList();
        else (settings.Drives, settings.Drive, settings.DrivesLeftOut) = (shown, null, null);
        settings.NewDrives = on;
    }

    protected override void Update()
    {
        var drives = SystemReadings.Drives();
        var shown = Shown(Settings, drives.Select(d => d.Name), SystemReadings.SystemDrive);
        var key = string.Join("|", shown);
        if (key != _shown)
        {
            _shown = key;
            Build(shown);
        }
        var tips = new List<string>();
        foreach (var (name, value, bar) in _drives)
        {
            var drive = drives.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
            value.Text = drive is null ? "–" : SystemReadings.Percent(drive.UsedShare);
            Fill(bar, drive?.UsedShare ?? 0);
            tips.Add(drive is null ? Short(name) : $"{Title(drive)} – " + Loc.Format("WidgetDriveFree", SystemReadings.Size(drive.Free), SystemReadings.Size(drive.Total)));
        }
        var tip = string.Join("\n", tips);
        if (!Equals(ToolTip, tip)) ToolTip = tip;
    }

    private void Build(List<string> shown)
    {
        _cells.Children.Clear();
        _drives = new();
        foreach (var name in shown)
        {
            var label = FaceText();
            label.Opacity = 0.7;
            label.FontSize = Math.Max(8, FaceFont - 2);
            label.Text = Short(name);
            var value = FaceText(bold: true);
            var bar = Bar(Math.Round(Look.Size * 0.9), Math.Max(3, Math.Round(Look.Size / 12)), Look.Text, MeterWidget.Dim(Look.Text));
            bar.Track.Margin = new Thickness(0, 2, 0, 0);
            var between = shown.Count > 1 ? 4 : 2;
            _cells.Children.Add(new StackPanel
            {
                Margin = Look.Horizontal ? new Thickness(between, 0, between, 0) : new Thickness(2, shown.Count > 1 ? 2 : 0, 2, shown.Count > 1 ? 2 : 0),
                VerticalAlignment = VerticalAlignment.Center, Children = { label, value, bar.Track },
            });
            _drives.Add((name, value, bar));
        }
    }

    private static string Short(string name) => name.TrimEnd('\\');

    private static string Title(DriveReading drive) => string.IsNullOrWhiteSpace(drive.Label) ? Short(drive.Name) : $"{drive.Label} ({Short(drive.Name)})";

    protected override Action? Program => Launch.ThisPC;

    public override void AddOptions(ItemsControl menu)
    {
        var there = SystemReadings.Drives();
        var names = there.Select(d => d.Name).ToList();
        var shown = Shown(Settings, names, SystemReadings.SystemDrive);
        var drives = new MenuItem { Header = Loc.Get("WidgetDrives") };
        foreach (var drive in there)
        {
            var name = drive.Name;
            var on = shown.Contains(name, StringComparer.OrdinalIgnoreCase);
            var entry = new MenuItem { Header = Title(drive), IsCheckable = true, IsChecked = on, IsEnabled = !on || shown.Count > 1 };
            entry.Click += (_, _) =>
            {
                Turn(Settings, name, entry.IsChecked, names, SystemReadings.SystemDrive);
                Changed();
            };
            drives.Items.Add(entry);
        }
        menu.Items.Add(drives);
        menu.Items.Add(Check("WidgetNewDrives", Settings.NewDrives, on =>
        {
            TurnNew(Settings, on, names, SystemReadings.SystemDrive);
            Changed();
        }));
        menu.Items.Add(Entry(Loc.Get("WidgetStorageSettings"), () => Open("ms-settings:storagesense")));
    }

    protected override FrameworkElement Details()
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
                drives.Children.Add(Heading(Title(d)));
                var bar = Bar(280, 6, d.UsedShare > 0.9 ? Theme.Brush(ThemeColor.Attention) : Accent, FlyoutTrack);
                Fill(bar, d.UsedShare);
                drives.Children.Add(bar.Track);
                drives.Children.Add(Line(Loc.Format("WidgetDriveFree", SystemReadings.Size(d.Free), SystemReadings.Size(d.Total)), 0.8));
            }
        });
        return panel;
    }
}
