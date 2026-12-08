using System.IO;
using Jardines.Models;
using Jardines.Native;
using Jardines.Services;
using Jardines.Views;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Tests;

/// <summary>v0.19: exact position and size, pictures, colored labels, gardens that show only sometimes, "New on the desktop".</summary>
public class PlacingAndMarkingTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    // ------------------------------------------------------------ when it shows

    [Fact]
    public void A_schedule_shows_on_its_days_between_its_hours()
    {
        var work = new GardenSchedule { Days = WeekDays.Weekdays, FromMinute = 9 * 60, ToMinute = 17 * 60 };
        var monday = new DateTime(2026, 12, 7); // a Monday

        Assert.True(work.ShowsAt(monday.AddHours(9)));
        Assert.True(work.ShowsAt(monday.AddHours(16).AddMinutes(59)));
        Assert.False(work.ShowsAt(monday.AddHours(17))); // the end is not included
        Assert.False(work.ShowsAt(monday.AddHours(8)));
        Assert.False(work.ShowsAt(monday.AddDays(5).AddHours(10))); // Saturday
    }

    [Fact]
    public void Hours_past_midnight_belong_to_the_day_they_start()
    {
        var friday = new DateTime(2026, 12, 11);
        var nights = new GardenSchedule { Days = WeekDays.Friday, FromMinute = 22 * 60, ToMinute = 2 * 60 };

        Assert.True(nights.ShowsAt(friday.AddHours(23)));
        Assert.True(nights.ShowsAt(friday.AddDays(1).AddHours(1))); // early Saturday: still Friday night
        Assert.False(nights.ShowsAt(friday.AddHours(1))); // early Friday belongs to Thursday night
        Assert.False(nights.ShowsAt(friday.AddDays(1).AddHours(23)));
        Assert.False(nights.ShowsAt(friday.AddHours(12)));
    }

    [Fact]
    public void Always_is_the_same_as_no_schedule_and_empty_limits_go_away()
    {
        var same = new GardenSchedule { Days = WeekDays.All, FromMinute = 600, ToMinute = 600 };
        same.Normalize();
        Assert.True(same.IsAlways); // from 10:00 to 10:00: all day

        var g = new GardenModel
        {
            Schedule = new GardenSchedule(),
            VirtualDesktops = new List<Guid>(),
            Picture = "  ",
            NewItemsDays = 90,
        };
        g.Normalize();
        Assert.Null(g.Schedule);
        Assert.Null(g.VirtualDesktops);
        Assert.Null(g.Picture);
        Assert.Equal(GardenModel.MaxNewItemsDays, g.NewItemsDays);

        var portal = new GardenModel { Kind = GardenKind.Portal, PortalPath = @"C:\x", NewItemsDays = 3 };
        portal.Normalize();
        Assert.Null(portal.NewItemsDays); // only gardens take new items
    }

    [Fact]
    public void A_garden_limited_to_some_desktops_shows_only_there_but_never_gets_lost()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), gone = Guid.NewGuid();
        var existing = new[] { a, b };

        Assert.True(VirtualDesktops.Shows(null, a, existing));
        Assert.True(VirtualDesktops.Shows(new[] { a }, a, existing));
        Assert.False(VirtualDesktops.Shows(new[] { a }, b, existing));
        Assert.True(VirtualDesktops.Shows(new[] { a }, null, existing)); // Windows doesn't say: show
        Assert.True(VirtualDesktops.Shows(new[] { gone }, b, existing)); // its desktop was removed: show everywhere
    }

    [Fact]
    public void Virtual_desktop_ids_are_read_sixteen_bytes_at_a_time()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var packed = a.ToByteArray().Concat(b.ToByteArray()).Concat(new byte[5]).ToArray(); // a stray tail is ignored

        Assert.Equal(new[] { a, b }, VirtualDesktops.Guids(packed));
        Assert.Empty(VirtualDesktops.Guids(null));
    }

    [Fact]
    public void Times_are_typed_as_hours_and_minutes()
    {
        Assert.Equal(9 * 60, SettingsWindow.ParseTime("9"));
        Assert.Equal(17 * 60 + 30, SettingsWindow.ParseTime(" 17:30 "));
        Assert.Equal(9 * 60 + 15, SettingsWindow.ParseTime("9.15"));
        Assert.Equal(24 * 60, SettingsWindow.ParseTime("24:00"));
        Assert.Null(SettingsWindow.ParseTime("25"));
        Assert.Null(SettingsWindow.ParseTime("9:60"));
        Assert.Null(SettingsWindow.ParseTime("-1"));
        Assert.Null(SettingsWindow.ParseTime("nine"));
        Assert.Equal("7:05", SettingsWindow.FormatTime(7 * 60 + 5));
    }

    // ------------------------------------------------------------ position and size

    [Fact]
    public void An_exact_place_is_kept_in_pixels_from_the_usable_area()
    {
        // A 150% screen to the right of the primary one, with the taskbar at its top (40 px).
        var primary = new MonitorInfo("P", R(0, 0, 1920, 1080), R(0, 0, 1920, 1040), 1, true);
        var right = new MonitorInfo("S", R(1920, 0, 4800, 1920), R(1920, 40, 4800, 1920), 1.5, false);
        var setup = DisplaySetup.Of(primary, right);

        var p = PlacementMath.FromExact(new PlacementMath.Exact("S", 300, 150, 600, 450), setup, 100, 60);
        Assert.Equal("S", p.Monitor);
        Assert.Equal((200.0, 100.0, 400.0, 300.0), (p.X, p.Y, p.Width, p.Height)); // DIPs

        Assert.Equal(new PlacementMath.Exact("S", 300, 150, 600, 450), PlacementMath.ToExact(p, setup));
        var onScreen = PlacementMath.ToPixels(p, p.Height, setup);
        Assert.Equal((1920 + 300, 40 + 150), (onScreen.Left, onScreen.Top));
    }

    [Fact]
    public void An_exact_place_stays_on_the_screen_and_not_too_small()
    {
        var screen = new MonitorInfo("P", R(0, 0, 1920, 1080), R(0, 0, 1920, 1040), 1, true);
        var setup = DisplaySetup.Of(screen);

        var off = PlacementMath.ToExact(PlacementMath.FromExact(new PlacementMath.Exact("P", 5000, -20, 400, 300), setup, 100, 60), setup);
        Assert.Equal(new PlacementMath.Exact("P", 1520, 0, 400, 300), off);

        var tiny = PlacementMath.ToExact(PlacementMath.FromExact(new PlacementMath.Exact("P", 10, 10, 5, 5), setup, 100, 60), setup);
        Assert.Equal((100, 60), (tiny.Width, tiny.Height));

        var huge = PlacementMath.ToExact(PlacementMath.FromExact(new PlacementMath.Exact("gone", 0, 0, 9999, 9999), setup, 100, 60), setup);
        Assert.Equal(new PlacementMath.Exact("P", 0, 0, 1920, 1040), huge); // an unknown screen: the primary one
    }

    // ------------------------------------------------------------ pictures

    [Fact]
    public void Kept_pictures_can_only_be_files_in_the_pictures_folder()
    {
        using var temp = new TempFolder();
        Assert.Equal(Path.Combine(temp.Path, "pictures", "abc.jpg"), GardenPictures.FullPath("pictures/abc.jpg", temp.Path));
        Assert.Null(GardenPictures.FullPath("config.json", temp.Path));
        Assert.Null(GardenPictures.FullPath("pictures/../config.json", temp.Path));
        Assert.Null(GardenPictures.FullPath("pictures/sub/abc.jpg", temp.Path));
        Assert.Null(GardenPictures.FullPath(@"C:\Windows\win.ini", temp.Path));
        Assert.Null(GardenPictures.FullPath(null, temp.Path));
    }

    private static string MakePicture(string folder, string name, System.Drawing.Color color)
    {
        var path = Path.Combine(folder, name);
        using var bmp = new System.Drawing.Bitmap(8, 6);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(color);
        bmp.Save(path, name.EndsWith(".png") ? System.Drawing.Imaging.ImageFormat.Png : System.Drawing.Imaging.ImageFormat.Jpeg);
        return path;
    }

    [Fact]
    public void A_chosen_picture_is_copied_once_under_a_name_from_its_content()
    {
        using var source = new TempFolder();
        using var settings = new TempFolder();
        var red = MakePicture(source.Path, "red.png", System.Drawing.Color.Red);
        var again = Path.Combine(source.Path, "copy of red.png");
        File.Copy(red, again);
        var photo = MakePicture(source.Path, "photo.jpeg", System.Drawing.Color.Blue);

        var name = GardenPictures.Import(red, settings.Path);
        Assert.Matches(@"^pictures/[0-9a-f]{16}\.png$", name);
        Assert.Equal(name, GardenPictures.Import(again, settings.Path)); // the same picture is kept once
        Assert.EndsWith(".jpg", GardenPictures.Import(photo, settings.Path));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(settings.Path, "pictures")).Length);
        Assert.True(File.Exists(GardenPictures.FullPath(name, settings.Path)));
        using (var loaded = System.Drawing.Image.FromFile(GardenPictures.FullPath(name, settings.Path)!)) Assert.Equal(8, loaded.Width);

        var fake = source.File("fake.png", 100); // zeros, not a picture
        Assert.ThrowsAny<Exception>(() => GardenPictures.Import(fake, settings.Path));
        Assert.ThrowsAny<Exception>(() => GardenPictures.Import(source.File("notes.txt", 10), settings.Path));
    }

    [Fact]
    public void Pictures_nothing_uses_any_more_are_cleaned_up()
    {
        using var settings = new TempFolder();
        var store = new ConfigStore(settings.Path);
        var folder = Path.Combine(settings.Path, "pictures");
        Directory.CreateDirectory(folder);
        foreach (var f in new[] { "used.png", "inbackup.png", "unused.png", "fresh.png" }) File.WriteAllText(Path.Combine(folder, f), "x");
        var old = DateTime.UtcNow.AddDays(-2);
        foreach (var f in new[] { "used.png", "inbackup.png", "unused.png" }) File.SetLastWriteTimeUtc(Path.Combine(folder, f), old);
        var backup = new AppConfig();
        backup.Gardens.Add(new GardenModel { Picture = "pictures/inbackup.png" });
        store.SaveTo(store.BackupPath(DateTime.Today), backup);

        var removed = GardenPictures.CleanUp(store, new[] { "used.png" }, DateTime.UtcNow.AddHours(-1));

        Assert.Equal(1, removed);
        Assert.Equal(new[] { "fresh.png", "inbackup.png", "used.png" }, Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void Pictures_fill_fit_center_or_tile()
    {
        // A 200×100 picture in a 100×100 garden.
        Assert.Equal(new System.Drawing.Rectangle(-50, 0, 200, 100), GardenPictures.Place(200, 100, 100, 100, PictureFit.Fill));
        Assert.Equal(new System.Drawing.Rectangle(0, 25, 100, 50), GardenPictures.Place(200, 100, 100, 100, PictureFit.Fit));
        Assert.Equal(new System.Drawing.Rectangle(-50, 0, 200, 100), GardenPictures.Place(200, 100, 100, 100, PictureFit.Center));
        Assert.Equal(new System.Drawing.Rectangle(0, 0, 200, 100), GardenPictures.Place(200, 100, 100, 100, PictureFit.Tile));
    }

    [Fact]
    public void The_picture_travels_with_a_copied_style()
    {
        var from = new GardenModel { Picture = "pictures/a.jpg", PictureFit = PictureFit.Tile };
        var to = new GardenModel();
        GardenStyle.Of(from).ApplyTo(to);
        Assert.Equal(("pictures/a.jpg", PictureFit.Tile), (to.Picture, to.PictureFit));
    }

    // ------------------------------------------------------------ labels

    [Fact]
    public void Labels_are_named_in_english_on_the_command_line()
    {
        Assert.Equal(ItemLabel.Red, ItemLabels.Parse("red"));
        Assert.Equal(ItemLabel.Purple, ItemLabels.Parse("PURPLE"));
        Assert.Equal(ItemLabel.None, ItemLabels.Parse("none"));
        Assert.Null(ItemLabels.Parse("3")); // numbers would slip through Enum.TryParse
        Assert.Null(ItemLabels.Parse("pink"));
        Assert.Null(ItemLabels.Parse(null));
    }

    [Fact]
    public void The_label_argument_needs_a_known_color_and_a_path()
    {
        Assert.Equal((ItemLabel.Green, @"C:\d\a.txt"), InstanceControl.LabelArgument(new[] { "--label", "green", @"C:\d\a.txt" }));
        Assert.Null(InstanceControl.LabelArgument(new[] { "--label", "green" }));
        Assert.Null(InstanceControl.LabelArgument(new[] { "--label", "teal", @"C:\d\a.txt" }));
        Assert.Null(InstanceControl.LabelArgument(new[] { "--label", "red", " " }));
        Assert.Null(InstanceControl.LabelArgument(new[] { "--settings" }));
    }

    [Fact]
    public void Sorting_by_label_follows_the_menu_order_with_unlabeled_last()
    {
        var labels = new Dictionary<string, ItemLabel>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\d\z.txt"] = ItemLabel.Red,
            [@"C:\d\b.txt"] = ItemLabel.Blue,
            [@"C:\d\a.txt"] = ItemLabel.Blue,
        };
        var sorted = GardenOptions.Sorted(new[] { @"C:\d\c.txt", @"C:\d\b.txt", @"C:\d\z.txt", @"C:\d\a.txt" }, GardenSort.Label, labels: labels);
        Assert.Equal(new[] { @"C:\d\z.txt", @"C:\d\a.txt", @"C:\d\b.txt", @"C:\d\c.txt" }, sorted);
    }

    [Fact]
    public void Search_finds_labeled_items_by_their_color_after_names()
    {
        var garden = new GardenModel { Title = "G" };
        var entries = new[]
        {
            new GardenManager.SearchEntry(garden, 0, @"C:\a", "budget.xlsx", "G", ItemLabel.Red),
            new GardenManager.SearchEntry(garden, 0, @"C:\b", "Redwood.jpg", "G"),
            new GardenManager.SearchEntry(garden, 0, @"C:\c", "notes.txt", "G", ItemLabel.Blue),
        };
        Assert.Equal(new[] { "Redwood.jpg", "budget.xlsx" }, SearchRanking.Rank(entries, "red", 10).Select(e => e.Name));
        Assert.True(ItemLabels.Matches(ItemLabel.Red, "re"));
        Assert.False(ItemLabels.Matches(ItemLabel.None, "re"));
        try
        {
            Loc.SetLanguage("es");
            Assert.True(ItemLabels.Matches(ItemLabel.Red, "roj")); // in the interface language
            Assert.True(ItemLabels.Matches(ItemLabel.Red, "red")); // and in English
        }
        finally
        {
            Loc.SetLanguage("en");
        }
    }

    [Fact]
    public void A_rule_can_label_what_it_sorts()
    {
        var rule = new SortRule { Extensions = new() { "pdf" }, Label = ItemLabel.Orange };
        Assert.EndsWith("→ Docs (label: Orange)", RuleEngine.Describe(rule, "Docs"));
        rule.Label = null;
        Assert.EndsWith("→ Docs", RuleEngine.Describe(rule, "Docs"));
    }

    // ------------------------------------------------------------ new on the desktop

    [Fact]
    public void New_items_leave_once_they_have_been_new_long_enough()
    {
        var arrived = new DateTime(2026, 12, 1, 10, 0, 0);
        Assert.False(NewItems.HasAged(arrived, 7, arrived.AddDays(6.9)));
        Assert.True(NewItems.HasAged(arrived, 7, arrived.AddDays(7)));
        Assert.True(NewItems.HasAged(arrived, 1, arrived.AddDays(3)));
    }

    // ------------------------------------------------------------ settings

    [Fact]
    public void The_new_settings_survive_saving_and_loading()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        var desk = Guid.NewGuid();
        var config = new AppConfig();
        config.Gardens.Add(new GardenModel
        {
            Title = "Inbox",
            Picture = "pictures/0123456789abcdef.jpg",
            PictureFit = PictureFit.Center,
            VirtualDesktops = new() { desk },
            Schedule = new GardenSchedule { Days = WeekDays.Weekend, FromMinute = 600, ToMinute = 720 },
            NewItemsDays = 5,
        });
        config.Rules.Add(new SortRule { Garden = config.Gardens[0].Id, Extensions = new() { "pdf" }, Label = ItemLabel.Yellow });
        config.Labels[@"C:\Users\x\Desktop\a.txt"] = ItemLabel.Green;
        config.Labels[@"C:\Users\x\Desktop\b.txt"] = ItemLabel.None; // dropped: no label
        config.NewSince[@"C:\Users\x\Desktop\a.txt"] = new DateTime(2026, 12, 1, 8, 0, 0);
        store.Save(config);

        var loaded = store.Load();
        loaded.Normalize(); // as the app does on start
        var g = loaded.Gardens.Single(x => x.Title == "Inbox");
        Assert.Equal(("pictures/0123456789abcdef.jpg", PictureFit.Center, 5), (g.Picture, g.PictureFit, g.NewItemsDays));
        Assert.Equal(new[] { desk }, g.VirtualDesktops);
        Assert.Equal((WeekDays.Weekend, 600, 720), (g.Schedule!.Days, g.Schedule.FromMinute, g.Schedule.ToMinute));
        Assert.Equal(ItemLabel.Yellow, loaded.Rules.Single().Label);
        Assert.Equal(ItemLabel.Green, loaded.Labels[@"c:\users\x\desktop\A.TXT"]); // any case, like Windows' names
        Assert.Single(loaded.Labels);
        Assert.Equal(new DateTime(2026, 12, 1, 8, 0, 0), loaded.NewSince[@"C:\Users\x\Desktop\a.txt"]);

        var plain = new AppConfig();
        plain.Gardens.Add(new GardenModel());
        var json = File.ReadAllText(store.ConfigPath);
        store.Save(plain);
        var plainJson = File.ReadAllText(store.ConfigPath);
        Assert.DoesNotContain("\"Picture\"", plainJson); // nothing written for what isn't used
        Assert.DoesNotContain("\"Schedule\"", plainJson);
        Assert.Contains("\"Picture\"", json);
    }

    [Fact]
    public void Every_new_text_is_translated()
    {
        var keys = new[]
            {
                "LabelMenu", "LabelNone", "SortByLabel", "RuleLabel", "RuleLabelNone", "RuleLabelShort", "VirtualDesktopNumber",
                "PictureLabel", "PictureChoose", "PictureRemove", "PictureChooseTitle", "PictureFailed", "PictureFitLabel",
                "PictureFill", "PictureFitWhole", "PictureTile", "PictureCenter", "PictureHint",
                "PositionHeading", "PositionMonitor", "PositionPlace", "PositionSize", "PositionHint",
                "WhenHeading", "WhenDesktops", "WhenOneDesktop", "WhenScheduled", "WhenFrom", "WhenTo", "WhenHoursHint", "WhenHiddenNow",
                "NewItemsHeading", "NewItemsBox", "NewItemsDays", "NewItemsOneDay", "NewItemsDayCount", "NewItemsHint", "NewItemsMenu",
                "NewItemsGardenTitle", "SetupNewItems", "SetupNewItemsHint",
            }
            .Concat(ItemLabels.All.Select(l => l.Key));
        foreach (var key in keys)
        {
            Assert.NotEqual(key, Loc.Get(key));
            try
            {
                Loc.SetLanguage("es");
                Assert.NotEqual(key, Loc.Get(key));
            }
            finally
            {
                Loc.SetLanguage("en");
            }
        }
    }
}
