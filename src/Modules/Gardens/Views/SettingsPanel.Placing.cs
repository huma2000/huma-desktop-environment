using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Gardens.Models;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// The Gardens tab's newer sections, built in code: a picture as the background, the exact position
/// and size, when the garden shows (virtual desktops, days and hours), and "New on the desktop".
/// Rebuilt each time a garden is loaded into the editor.
/// </summary>
public partial class SettingsPanel
{
    /// <summary>How long new items stay, offered in "New on the desktop".</summary>
    private static readonly int[] NewItemsDayChoices = { 1, 2, 3, 5, 7, 14, 30 };

    // ------------------------------------------------------------ helpers

    private DockPanel GardenRow(string labelKey, params UIElement[] controls)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }

    /// <summary>A small text box that applies what was typed on Enter or when it loses focus.</summary>
    private static TextBox CommitBox(string text, double width, Action<TextBox> commit)
    {
        var box = new TextBox { Text = text, Width = width, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var committed = text;
        void Commit()
        {
            if (box.Text == committed) return;
            commit(box);
            committed = box.Text;
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Commit();
            box.SelectAll();
            e.Handled = true;
        };
        return box;
    }

    /// <summary>The label colors (with a swatch each), and "none" first.</summary>
    private static void FillLabels(ComboBox box, string noneKey)
    {
        box.Items.Clear();
        box.Items.Add(Item(Loc.Get(noneKey), ItemLabel.None));
        foreach (var (key, value, hex) in ItemLabels.All)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new Ellipse
            {
                Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
            });
            content.Children.Add(new TextBlock { Text = Loc.Get(key) });
            box.Items.Add(new ComboBoxItem { Content = content, Tag = value });
        }
    }

    /// <summary>"9:00", "9", "21:30" or "24:00" as minutes since midnight.</summary>
    internal static int? ParseTime(string text)
    {
        var t = text.Trim().Replace('.', ':');
        if (t.Length == 0) return null;
        var parts = t.Split(':');
        if (parts.Length > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)) return null;
        var m = 0;
        if (parts.Length == 2 && (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m) || m > 59)) return null;
        var minutes = h * 60 + m;
        return minutes is >= 0 and <= 24 * 60 ? minutes : null;
    }

    internal static string FormatTime(int minutes) => $"{minutes / 60}:{minutes % 60:00}";

    // ------------------------------------------------------------ picture

    private UIElement PictureSection(GardenModel g)
    {
        var panel = new StackPanel();
        var choose = new Button { Content = Loc.Get("PictureChoose"), Margin = new Thickness(0, 0, 8, 0) };
        var remove = new Button { Content = Loc.Get("PictureRemove"), IsEnabled = g.Picture is not null };
        choose.Click += (_, _) => ChoosePicture(g);
        remove.Click += (_, _) =>
        {
            _manager.SetPicture(g, null, g.PictureFit);
            LoadGarden(g);
        };
        panel.Children.Add(GardenRow("PictureLabel", choose, remove));

        var fit = new ComboBox { IsEnabled = g.Picture is not null };
        Fill(fit, new[] { ("PictureFill", PictureFit.Fill), ("PictureFitWhole", PictureFit.Fit), ("PictureTile", PictureFit.Tile), ("PictureCenter", PictureFit.Center) }
            .Select(f => (Loc.Get(f.Item1), (object)f.Item2)));
        Select(fit, g.PictureFit);
        fit.SelectionChanged += (_, _) =>
        {
            if (fit.SelectedItem is not ComboBoxItem { Tag: PictureFit value } || value == g.PictureFit) return;
            g.PictureFit = value;
            _manager.ApplyGardenSettings(g, relayout: false);
        };
        panel.Children.Add(GardenRow("PictureFitLabel", fit));
        panel.Children.Add(new TextBlock { Text = Loc.Get("PictureHint"), Style = (Style)FindResource("Hint") });
        return panel;
    }

    private void ChoosePicture(GardenModel g)
    {
        var patterns = string.Join(";", GardenPictures.Extensions.Select(e => "*" + e));
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("PictureChooseTitle"),
            Filter = $"{Loc.Get("ImageFiles")}|{patterns}",
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        try
        {
            _manager.SetPicture(g, dlg.FileName, g.PictureFit);
        }
        catch (Exception ex)
        {
            Log.Error($"Using {dlg.FileName} as a garden's picture failed", ex);
            MessageBox.Show(OwnerWindow!, Loc.Format("PictureFailed", System.IO.Path.GetFileName(dlg.FileName)), Loc.Get("GardensName"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LoadGarden(g);
    }

    // ------------------------------------------------------------ position, when it shows, new items

    private UIElement PlacingSection(GardenModel g)
    {
        var panel = new StackPanel();
        AddPosition(panel, g);
        AddWhen(panel, g);
        if (g.Kind == GardenKind.Standard) AddNewItems(panel, g);
        return panel;
    }

    private void AddPosition(StackPanel panel, GardenModel g)
    {
        panel.Children.Add(Heading("PositionHeading"));
        var displays = _manager.CurrentDisplays();
        var place = _manager.ExactPlacement(g);

        var monitor = new ComboBox();
        Fill(monitor, displays.Monitors.Select((m, i) => (Loc.Format(m.IsPrimary ? "MonitorPrimary" : "MonitorOther",
            m.Bounds.Width, m.Bounds.Height, Math.Round(m.Scale * 100), i + 1), (object)m.Device)));
        Select(monitor, place.Monitor);

        TextBox? x = null, y = null, w = null, h = null;
        void Apply()
        {
            static int Read(TextBox box, int fallback) =>
                int.TryParse(box.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture, out var v) ? v : fallback;
            var now = _manager.ExactPlacement(g);
            var wanted = new PlacementMath.Exact(
                monitor.SelectedItem is ComboBoxItem { Tag: string device } ? device : now.Monitor,
                Read(x!, now.X), Read(y!, now.Y), Read(w!, now.Width), Read(h!, now.Height));
            var got = _manager.SetExactPlacement(g, wanted);
            // Show where it really went (kept on the screen, not smaller than a garden can be).
            x!.Text = $"{got.X}";
            y!.Text = $"{got.Y}";
            w!.Text = $"{got.Width}";
            h!.Text = $"{got.Height}";
        }
        x = CommitBox($"{place.X}", 70, _ => Apply());
        y = CommitBox($"{place.Y}", 70, _ => Apply());
        w = CommitBox($"{place.Width}", 70, _ => Apply());
        h = CommitBox($"{place.Height}", 70, _ => Apply());
        monitor.SelectionChanged += (_, _) => Apply();

        panel.Children.Add(GardenRow("PositionMonitor", monitor));
        panel.Children.Add(GardenRow("PositionPlace", x, y));
        panel.Children.Add(GardenRow("PositionSize", w, h));
        panel.Children.Add(new TextBlock { Text = Loc.Get("PositionHint"), Style = (Style)FindResource("Hint") });
    }

    private void AddWhen(StackPanel panel, GardenModel g)
    {
        panel.Children.Add(Heading("WhenHeading"));
        var note = new TextBlock { Style = (Style)FindResource("Hint"), FontWeight = FontWeights.SemiBold }; // "hidden right now", at the end

        // ---- virtual desktops
        var desktops = VirtualDesktops.List();
        if (desktops.Count > 1 || g.VirtualDesktops is not null)
        {
            panel.Children.Add(new TextBlock { Text = Loc.Get("WhenDesktops"), Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
            var boxes = new List<(CheckBox Box, Guid Id)>();
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var d in desktops)
            {
                var box = new CheckBox { Content = d.Name, IsChecked = g.VirtualDesktops?.Contains(d.Id) == true, Margin = new Thickness(0, 0, 14, 0) };
                box.Click += (_, _) =>
                {
                    var ticked = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Id).ToList();
                    _manager.SetShowConditions(g, ticked, g.Schedule);
                    UpdateWhenNote();
                };
                boxes.Add((box, d.Id));
                wrap.Children.Add(box);
            }
            panel.Children.Add(wrap);
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = Loc.Get("WhenOneDesktop"), Style = (Style)FindResource("Hint") });
        }

        // ---- days and hours
        var scheduled = new CheckBox { Content = Loc.Get("WhenScheduled"), IsChecked = g.Schedule is not null };
        panel.Children.Add(scheduled);
        var details = new StackPanel { Margin = new Thickness(22, 4, 0, 0), Visibility = g.Schedule is null ? Visibility.Collapsed : Visibility.Visible };
        panel.Children.Add(details);
        scheduled.Click += (_, _) =>
        {
            // Starts as working hours: "every day, all day" would be the same as no schedule.
            _manager.SetShowConditions(g, g.VirtualDesktops,
                scheduled.IsChecked == true ? new GardenSchedule { Days = WeekDays.Weekdays, FromMinute = 9 * 60, ToMinute = 17 * 60 } : null);
            LoadGarden(g);
        };

        if (g.Schedule is { } schedule)
        {
            var days = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var names = Loc.Culture.DateTimeFormat.AbbreviatedDayNames;
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            {
                var flag = GardenSchedule.DayOf(day);
                var box = new CheckBox { Content = names[(int)day], IsChecked = schedule.Days.HasFlag(flag), Margin = new Thickness(0, 0, 12, 0) };
                box.Click += (_, _) =>
                {
                    var changed = new GardenSchedule { Days = box.IsChecked == true ? schedule.Days | flag : schedule.Days & ~flag, FromMinute = schedule.FromMinute, ToMinute = schedule.ToMinute };
                    SetSchedule(g, changed);
                };
                days.Children.Add(box);
            }
            details.Children.Add(days);

            TextBox? from = null;
            TextBox? to = null;
            void ApplyHours()
            {
                var f = ParseTime(from!.Text) ?? schedule.FromMinute;
                var t = ParseTime(to!.Text) ?? schedule.ToMinute;
                SetSchedule(g, new GardenSchedule { Days = schedule.Days, FromMinute = Math.Min(f, 24 * 60 - 1), ToMinute = Math.Max(t, 1) });
            }
            from = CommitBox(FormatTime(schedule.FromMinute), 60, _ => ApplyHours());
            to = CommitBox(FormatTime(schedule.ToMinute), 60, _ => ApplyHours());
            var hours = new DockPanel { Style = (Style)FindResource("Row") };
            hours.Children.Add(new TextBlock { Text = Loc.Get("WhenFrom"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            hours.Children.Add(from);
            hours.Children.Add(new TextBlock { Text = Loc.Get("WhenTo"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            hours.Children.Add(to);
            details.Children.Add(hours);
            details.Children.Add(new TextBlock { Text = Loc.Get("WhenHoursHint"), Style = (Style)FindResource("Hint") });
        }

        panel.Children.Add(note);
        void UpdateWhenNote()
        {
            var hidden = !_manager.AllowedNow(g);
            note.Text = hidden ? Loc.Get("WhenHiddenNow") : "";
            note.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateWhenNote();
    }

    /// <summary>A changed schedule; every day and all day turns it off (it's the same as none).</summary>
    private void SetSchedule(GardenModel g, GardenSchedule schedule)
    {
        schedule.Normalize();
        _manager.SetShowConditions(g, g.VirtualDesktops, schedule.IsAlways ? null : schedule);
        LoadGarden(g);
    }

    private void AddNewItems(StackPanel panel, GardenModel g)
    {
        panel.Children.Add(Heading("NewItemsHeading"));
        var on = new CheckBox { Content = Loc.Get("NewItemsBox"), IsChecked = g.NewItemsDays is not null };
        on.Click += (_, _) =>
        {
            _manager.SetNewItemsGarden(g, on.IsChecked == true ? 7 : null);
            LoadGarden(g);
        };
        panel.Children.Add(on);

        var days = new ComboBox { IsEnabled = g.NewItemsDays is not null };
        var choices = NewItemsDayChoices.ToList();
        if (g.NewItemsDays is { } current && !choices.Contains(current)) choices.Add(current); // a value from the settings file
        Fill(days, choices.OrderBy(d => d).Select(d => ((d == 1 ? Loc.Get("NewItemsOneDay") : Loc.Format("NewItemsDayCount", d)), (object)d)));
        Select(days, g.NewItemsDays ?? 7);
        days.SelectionChanged += (_, _) =>
        {
            if (g.NewItemsDays is not null && days.SelectedItem is ComboBoxItem { Tag: int d } && d != g.NewItemsDays)
                _manager.SetNewItemsGarden(g, d);
        };
        var row = GardenRow("NewItemsDays", days);
        row.Margin = new Thickness(22, row.Margin.Top, row.Margin.Right, row.Margin.Bottom);
        panel.Children.Add(row);
        panel.Children.Add(new TextBlock { Text = Loc.Get("NewItemsHint"), Style = (Style)FindResource("Hint") });
    }
}
