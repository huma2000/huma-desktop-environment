using System.IO;
using System.Windows;
using System.Windows.Controls;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// The choices of the gardens' setup, and their pages: what's on the desktop by kind (a garden for
/// each kind chosen, with the rules that keep sorting new items the same way; kinds with nothing on
/// the desktop are not offered), and the search. Used by the gardens' own setup
/// (<see cref="SetupWizard"/>) and by HDE's welcome at the very first start. Run again later, it
/// can either sort only what isn't in a garden yet, or start over and replace the gardens.
/// </summary>
internal sealed class GardenSetup
{
    private readonly GardenManager _manager;
    private readonly bool _firstRun;
    private readonly List<Row> _rows = new();
    private readonly CheckBox _keepSorting;
    /// <summary>Also a "New on the desktop" garden (offered when this page has none).</summary>
    private readonly CheckBox _newItems;
    private PowerToysPanel? _powerToys;

    /// <param name="Loose">This kind's desktop items that aren't in a garden yet.</param>
    /// <param name="All">All of this kind's desktop items (starting over).</param>
    private sealed record Row(SetupCategory Category, List<string> Loose, List<string> All, CheckBox Box, TextBox Title);

    public GardenSetup(GardenManager manager, bool firstRun)
    {
        _manager = manager;
        _firstRun = firstRun;

        // What's on the desktop now, by kind: all of it, and what isn't in a garden yet.
        var now = DateTime.Now;
        var windows = manager.WindowsIcons();
        var all = windows.Concat(DesktopSetup.DesktopItems()).ToList();
        var loose = DesktopSetup.Group(all.Where(p => !manager.IsGrouped(p)), p => RuleEngine.Read(p), now, windows);
        var grouped = DesktopSetup.Group(all, p => RuleEngine.Read(p), now, windows);
        for (var i = 0; i < grouped.Count; i++)
        {
            var box = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var title = new TextBox { Text = grouped[i].Category.Title, Width = 230 };
            box.Click += (_, _) => title.IsEnabled = box.IsChecked == true;
            _rows.Add(new Row(grouped[i].Category, loose[i].Items, grouped[i].Items, box, title));
        }
        _keepSorting = new CheckBox { Content = Loc.Get("SetupKeepSorting"), IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
        _newItems = new CheckBox { Content = Loc.Get("SetupNewItems"), Margin = new Thickness(0, 8, 0, 0) };

        // Run again with gardens already there: sort only what's left, or start over.
        var gardens = manager.StandardGardenCount;
        if (!firstRun && gardens > 0)
        {
            AddMode = new RadioButton { Content = Loc.Get("SetupModeAdd"), GroupName = "SetupMode", Margin = new Thickness(0, 4, 0, 0) };
            StartOverMode = new RadioButton { Content = Loc.Format("SetupModeStartOver", gardens), GroupName = "SetupMode", Margin = new Thickness(0, 8, 0, 0) };
            // Nothing left to sort: starting over is the only thing that does anything.
            (loose.All(g => g.Items.Count == 0) ? StartOverMode : AddMode).IsChecked = true;
            AddMode.Checked += (_, _) => ResetRows();
            StartOverMode.Checked += (_, _) => ResetRows();
        }
        ResetRows();
    }

    /// <summary>Run again with gardens there: sort only what isn't in one (null the first time).</summary>
    public RadioButton? AddMode { get; }

    /// <summary>Run again with gardens there: replace them (null the first time).</summary>
    public RadioButton? StartOverMode { get; }

    /// <summary>Starting over: the current gardens are replaced, so every desktop item is sorted again.</summary>
    private bool StartOver => StartOverMode?.IsChecked == true;

    private List<string> ItemsOf(Row r) => StartOver ? r.All : r.Loose;

    private IEnumerable<Row> Chosen => _rows.Where(r => r.Box.IsChecked == true && ItemsOf(r).Count > 0);

    /// <summary>Whether finishing makes gardens (the button says "Create gardens" then).</summary>
    public bool MakesGardens => Chosen.Any();

    /// <summary>Every kind that has items is ticked; empty ones can't be.</summary>
    private void ResetRows()
    {
        foreach (var r in _rows)
        {
            var any = ItemsOf(r).Count > 0;
            r.Box.IsChecked = any;
            r.Box.IsEnabled = any;
            r.Title.IsEnabled = any;
        }
    }

    internal static StackPanel Paragraphs(string text)
    {
        var panel = new StackPanel();
        foreach (var p in text.Split("\n\n"))
            panel.Children.Add(new TextBlock { Text = p, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        return panel;
    }

    internal static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHint");
        return hint;
    }

    /// <summary>A garden for each kind of item on the desktop: which ones, and their names.</summary>
    public UIElement GardensPage()
    {
        var panel = new StackPanel();
        if (_rows.All(r => ItemsOf(r).Count == 0))
        {
            panel.Children.Add(Paragraphs(Loc.Get("SetupNothing") + (_firstRun ? "\n\n" + Loc.Get("SetupNothingFirstRun") : "")));
            AddNewItemsChoice(panel); // a tidy desktop is where it helps most
            return panel;
        }

        panel.Children.Add(new TextBlock { Text = Loc.Get("SetupGardensHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var row in _rows)
        {
            var items = ItemsOf(row);
            Detach(row.Box);
            Detach(row.Title);
            var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            line.Children.Add(row.Box);
            line.Children.Add(row.Title);
            var count = new TextBlock
            {
                Text = items.Count > 0 ? Loc.Format("SetupItemCount", items.Count) : Loc.Get("SetupEmpty"),
                Margin = new Thickness(12, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
            line.Children.Add(count);
            line.Opacity = items.Count > 0 ? 1 : 0.6;
            panel.Children.Add(line);

            if (items.Count > 0)
            {
                var examples = string.Join(", ", items.Take(4).Select(p => Path.GetFileNameWithoutExtension(GardenManager.DisplayNameOf(p)))) + (items.Count > 4 ? ", …" : "");
                var hint = Hint(Loc.Format("SetupExamples", examples));
                hint.Margin = new Thickness(26, 2, 0, 2);
                hint.TextTrimming = TextTrimming.CharacterEllipsis;
                hint.TextWrapping = TextWrapping.NoWrap;
                hint.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
                panel.Children.Add(hint);
            }
        }
        Detach(_keepSorting);
        panel.Children.Add(_keepSorting);
        AddNewItemsChoice(panel);
        return panel;
    }

    private void AddNewItemsChoice(Panel panel)
    {
        Detach(_newItems);
        if (_manager.NewItemsGardenNow() is not null && !StartOver) return; // there is one already
        panel.Children.Add(_newItems);
        var hint = Hint(Loc.Get("SetupNewItemsHint"));
        hint.Margin = new Thickness(22, 2, 0, 0);
        panel.Children.Add(hint);
    }

    /// <summary>The search: Gardens' own or PowerToys' (applied as chosen, like in the settings).</summary>
    public UIElement PowerToysPage()
    {
        var panel = Paragraphs(Loc.Format("SetupPowerToysText", _manager.Config.Shortcuts.Search));
        _powerToys ??= new PowerToysPanel(_manager, heading: false);
        Detach(_powerToys);
        _powerToys.Refresh();
        panel.Children.Add(_powerToys);
        return panel;
    }

    /// <summary>What finishing will do, for the last page.</summary>
    public string Summary()
    {
        var chosen = Chosen.ToList();
        var summary = chosen.Count > 0
            ? Loc.Format("SetupSummary", chosen.Count, chosen.Sum(r => ItemsOf(r).Count))
            : _firstRun ? Loc.Get("SetupSummaryEmpty") : Loc.Get("SetupSummaryNone");
        if (StartOver && chosen.Count > 0) summary += "\n\n" + Loc.Format("SetupSummaryStartOver", _manager.StandardGardenCount);
        return summary;
    }

    /// <summary>How to make another garden, for the last page.</summary>
    public string Tips()
    {
        var s = _manager.Config.Shortcuts;
        return Loc.Format("SetupTips", s.DrawGarden.Enabled ? MouseGestures.Describe(s.DrawGarden, drag: true) : Loc.Get("NewGarden"));
    }

    /// <summary>Controls are kept across pages (so choices survive Back); take one out of its old page first.</summary>
    internal static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel p) p.Children.Remove(e);
    }

    /// <summary>Makes the gardens chosen.</summary>
    public void Apply()
    {
        var plan = Chosen
            .Select(r => new SetupGarden(r.Category, string.IsNullOrWhiteSpace(r.Title.Text) ? r.Category.Title : r.Title.Text.Trim(), ItemsOf(r)))
            .ToList();
        // Starting over with nothing chosen does nothing: the gardens are only replaced by new ones.
        var startOver = StartOver && plan.Count > 0;
        var newItems = _newItems.IsChecked == true && (startOver || _manager.NewItemsGardenNow() is null) ? Loc.Get("NewItemsGardenTitle") : null;
        if (plan.Count > 0 || newItems is not null) _manager.CreateSetupGardens(plan, _keepSorting.IsChecked == true, startOver, newItems);
        else if (_firstRun && _manager.Config.Gardens.Count == 0) _manager.CreateGarden(Loc.Get("NewGarden"));
    }

    /// <summary>Closed without finishing the very first time: one empty garden, as before there was a setup.</summary>
    public void Skipped()
    {
        if (_firstRun && _manager.Config.Gardens.Count == 0) _manager.CreateGarden(Loc.Get("NewGarden"));
    }
}
