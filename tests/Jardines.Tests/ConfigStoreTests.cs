using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Saving and loading config.json, including files written by older versions.</summary>
public class ConfigStoreTests
{
    private readonly ConfigStore _store = new();

    /// <summary>A garden list saved by v0.7 (one item list per garden, extension rules, the old shortcut fields).</summary>
    private const string V07Config = """
        {
          "Version": 7,
          "Language": "es",
          "QuickHideTrigger": "ShiftDoubleClick",
          "DrawToCreate": false,
          "Theme": "Dark",
          "Gardens": [
            {
              "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
              "Title": "Documentos",
              "Kind": "Standard",
              "Color": "#1E3A5F",
              "Opacity": 0.6,
              "Items": [ "C:\\Users\\me\\Desktop\\a.pdf", "C:\\Users\\me\\Desktop\\b.docx" ],
              "AutoCollect": [ ".pdf", "folder" ]
            },
            {
              "Title": "Fotos",
              "Kind": "Portal",
              "PortalPath": "C:\\Fotos"
            }
          ]
        }
        """;

    [Fact]
    public void Saving_and_loading_keeps_everything()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        var garden = new GardenModel
        {
            Title = "Work",
            Color = "#1E4D2B",
            Opacity = 0.7,
            Blur = true,
            Locked = true,
            IconStyle = GardenIconStyle.Drawn,
            View = PortalView.Details,
            Page = 1,
            Tabs = { new GardenTab { Name = "Main", Items = { @"C:\Desk\a.txt" } }, new GardenTab { Name = "Old", Items = { @"C:\Desk\b.txt" } } },
            ActiveTab = 1,
        };
        var config = new AppConfig
        {
            Language = "es",
            Theme = AppTheme.Light,
            Pages = { "Home", "Work" },
            CurrentPage = 1,
            Gardens = { garden },
            Rules =
            {
                new SortRule { Garden = garden.Id, Tab = garden.Tabs[1].Id, Kind = RuleKind.Files, Extensions = { ".pdf" },
                               NamePattern = "inv*", Regex = @"\d+", MinSizeKB = 1, MaxSizeKB = 2, OlderThanDays = 30, Enabled = false },
            },
            Shortcuts =
            {
                Peek = "Ctrl+F9",
                QuickHide = new MouseGestureSetting { Button = MouseButtonChoice.Middle, Click = ClickKind.Click, Modifiers = "Ctrl+Shift" },
                TitleDoubleClick = TitleDoubleClickAction.Nothing,
                InvertPageWheel = true,
            },
        };

        _store.SaveTo(path, config);
        var loaded = _store.LoadFrom(path)!;

        Assert.Equal("es", loaded.Language);
        Assert.Equal(AppTheme.Light, loaded.Theme);
        Assert.Equal(new[] { "Home", "Work" }, loaded.Pages);
        Assert.Equal(1, loaded.CurrentPage);

        var g = Assert.Single(loaded.Gardens);
        Assert.Equal(garden.Id, g.Id);
        Assert.Equal("Work", g.Title);
        Assert.True(g.Blur);
        Assert.True(g.Locked);
        Assert.Equal(GardenIconStyle.Drawn, g.IconStyle);
        Assert.Equal(PortalView.Details, g.View);
        Assert.Equal(1, g.Page);
        Assert.Equal(new[] { "Main", "Old" }, g.Tabs.Select(t => t.Name));
        Assert.Equal(1, g.ActiveTab);
        Assert.Equal(new[] { @"C:\Desk\b.txt" }, g.Items);

        var r = Assert.Single(loaded.Rules);
        Assert.Equal(garden.Tabs[1].Id, r.Tab);
        Assert.False(r.Enabled);
        Assert.Equal(RuleKind.Files, r.Kind);
        Assert.Equal("inv*", r.NamePattern);
        Assert.Equal(@"\d+", r.Regex);
        Assert.Equal(1, r.MinSizeKB);
        Assert.Equal(2, r.MaxSizeKB);
        Assert.Null(r.ModifiedWithinDays);
        Assert.Equal(30, r.OlderThanDays);

        Assert.Equal("Ctrl+F9", loaded.Shortcuts.Peek);
        Assert.Equal(MouseButtonChoice.Middle, loaded.Shortcuts.QuickHide.Button);
        Assert.Equal(ClickKind.Click, loaded.Shortcuts.QuickHide.Click);
        Assert.Equal("Ctrl+Shift", loaded.Shortcuts.QuickHide.Modifiers);
        Assert.Equal(TitleDoubleClickAction.Nothing, loaded.Shortcuts.TitleDoubleClick);
        Assert.True(loaded.Shortcuts.InvertPageWheel);
    }

    [Fact]
    public void Enums_are_written_as_words_and_old_fields_are_not_written()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        var config = new AppConfig { Theme = AppTheme.Dark, Gardens = { new GardenModel { Tabs = { new GardenTab { Items = { "a" } } } } } };
        config.Normalize();
        _store.SaveTo(path, config);
        var json = File.ReadAllText(path);

        Assert.Contains("\"Theme\": \"Dark\"", json);
        Assert.Contains("\"Button\": \"Left\"", json);
        Assert.DoesNotContain("AutoCollect", json);
        Assert.DoesNotContain("QuickHideTrigger", json);
        Assert.DoesNotContain("DrawToCreate", json);
        Assert.DoesNotContain("\"Hotkeys\"", json);
        Assert.DoesNotContain("LegacyItems", json);
        Assert.DoesNotContain("AllItems", json);       // computed, not stored
        Assert.DoesNotContain("EffectiveOverflow", json);
        Assert.DoesNotContain("DrawsItems", json);
    }

    [Fact]
    public void Title_bar_opacity_round_trips_and_older_files_mean_automatic()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        var config = new AppConfig
        {
            Gardens = { new GardenModel { Title = "clear", TitleOpacity = 0 }, new GardenModel { Title = "auto" } },
        };
        _store.SaveTo(path, config);
        var loaded = _store.LoadFrom(path)!;
        Assert.Equal(0, loaded.Gardens[0].TitleOpacity);   // transparent is kept, not mistaken for "unset"
        Assert.Null(loaded.Gardens[1].TitleOpacity);

        File.WriteAllText(path, """{ "Gardens": [ { "Title": "old" } ] }""");
        Assert.Null(_store.LoadFrom(path)!.Gardens[0].TitleOpacity);
    }

    [Fact]
    public void Items_are_stored_only_inside_tabs()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        var config = new AppConfig { Gardens = { new GardenModel { Tabs = { new GardenTab { Items = { "only-in-tab" } } } } } };
        _store.SaveTo(path, config);

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var garden = doc.RootElement.GetProperty("Gardens")[0];
        Assert.False(garden.TryGetProperty("Items", out _));
        Assert.Equal("only-in-tab", garden.GetProperty("Tabs")[0].GetProperty("Items")[0].GetString());
    }

    [Fact]
    public void A_config_from_v07_loads_and_is_brought_up_to_date()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, V07Config);

        var config = GardenManager.Prepare(_store.LoadFrom(path)!);

        Assert.True(config.Version >= 8);
        Assert.Equal("es", config.Language);
        Assert.Single(config.Pages);

        var docs = config.Gardens[0];
        Assert.Equal(new[] { @"C:\Users\me\Desktop\a.pdf", @"C:\Users\me\Desktop\b.docx" }, docs.Items);
        Assert.Single(docs.Tabs);
        Assert.Null(docs.LegacyItems);
        Assert.Null(docs.AutoCollect);

        // ".pdf, folder" became two rules for that garden.
        Assert.Equal(2, config.Rules.Count);
        Assert.All(config.Rules, r => Assert.Equal(docs.Id, r.Garden));
        Assert.Contains(config.Rules, r => r.Kind == RuleKind.Files && r.Extensions.SequenceEqual(new[] { ".pdf" }));
        Assert.Contains(config.Rules, r => r.Kind == RuleKind.Folders);

        // Shift + double-click and "don't draw gardens" carried over.
        Assert.Equal("Shift", config.Shortcuts.QuickHide.Modifiers);
        Assert.True(config.Shortcuts.QuickHide.Enabled);
        Assert.False(config.Shortcuts.DrawGarden.Enabled);
        Assert.Null(config.QuickHideTrigger);
        Assert.Null(config.DrawToCreate);

        // The portal still works.
        Assert.Equal(GardenKind.Portal, config.Gardens[1].Kind);
        Assert.Equal(@"C:\Fotos", config.Gardens[1].PortalPath);
    }

    [Fact]
    public void Preparing_twice_does_not_duplicate_rules()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, V07Config);

        var config = GardenManager.Prepare(_store.LoadFrom(path)!);
        GardenManager.Prepare(config);
        Assert.Equal(2, config.Rules.Count);
    }

    [Fact]
    public void An_upgraded_config_saves_and_reloads_without_losing_the_upgrade()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, V07Config);

        _store.SaveTo(path, GardenManager.Prepare(_store.LoadFrom(path)!));
        var again = GardenManager.Prepare(_store.LoadFrom(path)!);

        Assert.Equal(2, again.Rules.Count);
        Assert.Equal(2, again.Gardens[0].Items.Count);
        Assert.Equal("Shift", again.Shortcuts.QuickHide.Modifiers);
    }

    [Fact]
    public void Missing_or_broken_files_load_as_nothing()
    {
        using var temp = new TempFolder();
        Assert.Null(_store.LoadFrom(Path.Combine(temp.Path, "missing.json")));

        var broken = Path.Combine(temp.Path, "broken.json");
        File.WriteAllText(broken, "{ \"Gardens\": [ { \"Title\": ");
        Assert.Null(_store.LoadFrom(broken));
    }

    [Fact]
    public void An_almost_empty_file_gets_every_default()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, "{}");
        var config = GardenManager.Prepare(_store.LoadFrom(path)!);

        Assert.Single(config.Pages);
        Assert.Empty(config.Gardens);
        Assert.Equal("Win+Alt+Space", config.Shortcuts.Peek);
        Assert.Equal("Ctrl", config.Shortcuts.QuickHide.Modifiers);
    }

    [Fact]
    public void Unknown_fields_from_newer_versions_are_ignored()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, """{ "Language": "en", "SomethingFromTheFuture": { "x": 1 } }""");
        Assert.Equal("en", _store.LoadFrom(path)!.Language);
    }

    [Fact]
    public void Saving_replaces_the_file_and_leaves_no_temporary_file()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "sub", "config.json");
        _store.SaveTo(path, new AppConfig { Language = "en" });
        _store.SaveTo(path, new AppConfig { Language = "es" });

        Assert.Equal("es", _store.LoadFrom(path)!.Language);
        Assert.False(File.Exists(path + ".tmp"));
    }
}
