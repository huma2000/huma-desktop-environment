using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Huma.Core.Widgets;

/// <summary>The processor or memory: how much is in use, as a number and a bar; details when clicked.</summary>
internal sealed class MeterWidget : Widget
{
    private readonly TextBlock _value;
    private readonly (Border Track, Border Fill) _bar;

    public MeterWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        var label = FaceText();
        label.Opacity = 0.7;
        label.FontSize = Math.Max(8, FaceFont - 2);
        label.Text = Loc.Get(settings.Kind == WidgetKind.Cpu ? "WidgetCpuShort" : "WidgetMemoryShort");
        _value = FaceText(bold: true);
        _bar = Bar(Math.Round(look.Size * 0.9), Math.Max(3, Math.Round(look.Size / 12)), look.Text, Dim(look.Text));
        _bar.Track.Margin = new Thickness(0, 2, 0, 0);
        SetFace(new StackPanel { Margin = new Thickness(2, 0, 2, 0), Children = { label, _value, _bar.Track } });
    }

    /// <summary>The CPU reading kept from the last tick, to show with this one's.</summary>
    private double? _cpuHeld;

    internal static Brush Dim(Brush text)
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
                if (Settings.Cores) SystemReadings.Cores(); // their minute, for the details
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
            default:
                var memory = SystemReadings.Memory();
                Show(memory.LoadPercent / 100.0, Loc.Format("WidgetMemoryUse", SystemReadings.Size(memory.Used), SystemReadings.Size(memory.Total)));
                break;
        }
    }

    private void Show(double share, string tip)
    {
        _value.Text = SystemReadings.Percent(share);
        Fill(_bar, share);
        ToolTip = tip;
    }

    protected override Action? Program => () => Open("taskmgr.exe");

    public override void AddOptions(ItemsControl menu)
    {
        if (Settings.Kind == WidgetKind.Cpu) menu.Items.Add(Check("WidgetCores", Settings.Cores, on => { Settings.Cores = on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetTaskManager"), () => Open("taskmgr.exe")));
    }

    // ------------------------------------------------------------ the flyout

    protected override FrameworkElement Details() => Settings.Kind switch
    {
        WidgetKind.Cpu => CpuDetails(),
        _ => MemoryDetails(),
    };

    private FrameworkElement CpuDetails()
    {
        var panel = new StackPanel { Width = 280 };
        panel.Children.Add(Line(Loc.Get("WidgetCpu"), 0.7));
        var show = Settings.Cores ? CoreGraphs(panel) : TotalGraph(panel);
        if (ProcessorName() is { } name) panel.Children.Add(Line(name, 0.8));
        panel.Children.Add(Line(Loc.Format("WidgetProcessorCount", Environment.ProcessorCount), 0.8));
        var up = Line("", 0.8);
        panel.Children.Add(up);
        panel.Children.Add(Link(Loc.Get("WidgetTaskManager"), () => Launch.Open("taskmgr.exe")));
        WidgetTicker.Follow(panel, () =>
        {
            show();
            var time = TimeSpan.FromMilliseconds(Environment.TickCount64);
            up.Text = Loc.Format("WidgetUpTime", $"{(int)time.TotalDays}:{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}");
        });
        return panel;
    }

    private static (Border Box, Polyline Line) GraphBox(double width, double height)
    {
        var line = new Polyline { Stroke = Accent, StrokeThickness = 1.5 };
        return (Rounded(new Border { Height = height, Width = width, Background = FlyoutTrack, ClipToBounds = true, Child = new Canvas { Children = { line } } }), line);
    }

    private static Action TotalGraph(StackPanel panel)
    {
        var value = Big();
        panel.Children.Add(value);
        var (box, graph) = GraphBox(280, 64);
        box.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(box);
        return () =>
        {
            value.Text = SystemReadings.Percent(SystemReadings.Cpu());
            graph.Points = Graph(SystemReadings.CpuHistory, 280, 64);
        };
    }

    /// <summary>A graph per core with its use (only when pointed at, if there are too many to write it).</summary>
    private static Action CoreGraphs(StackPanel panel)
    {
        const double gap = 4;
        var count = Math.Max(1, SystemReadings.Cores().Count);
        var (columns, height) = CoreGrid(count);
        var width = Math.Floor((280 + gap) / columns - gap);
        var grid = new WrapPanel { Width = 280 + gap, Margin = new Thickness(0, 6, -gap, 0) };
        var cells = new List<(Border Box, Polyline Line, TextBlock? Use)>();
        for (var i = 0; i < count; i++)
        {
            var (box, line) = GraphBox(width, height);
            TextBlock? use = null;
            var cell = new StackPanel { Margin = new Thickness(0, 0, gap, gap), Children = { box } };
            if (columns <= 4) cell.Children.Add(use = new TextBlock { FontSize = Theme.Scaled(11), HorizontalAlignment = HorizontalAlignment.Center });
            grid.Children.Add(cell);
            cells.Add((box, line, use));
        }
        panel.Children.Add(grid);
        return () =>
        {
            var cores = SystemReadings.Cores();
            for (var i = 0; i < Math.Min(cores.Count, cells.Count); i++)
            {
                var use = cores[i].Count == 0 ? "–" : SystemReadings.Percent(cores[i][^1]);
                cells[i].Line.Points = Graph(cores[i], width, height);
                if (cells[i].Use is { } text) text.Text = use;
                cells[i].Box.ToolTip = Loc.Format("WidgetCoreUse", i + 1, use);
            }
        };
    }

    /// <summary>How many cores go in a row and how tall each graph is, so that many still fit on the screen.</summary>
    internal static (int Columns, double Height) CoreGrid(int count) => count switch
    {
        <= 4 => (2, 48), <= 16 => (4, 36), <= 64 => (8, 28), _ => (16, 16),
    };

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

}
