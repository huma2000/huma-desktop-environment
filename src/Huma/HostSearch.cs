namespace Huma;

/// <summary>
/// What HUMA itself offers to searches (every module's commands, the settings' sections, Windows'
/// virtual desktops), the server that answers HUMA's page in the Command Palette, and the command
/// that opens it. Modules add their own things (docks' tabs and widgets, magic wheels, garden pages).
/// </summary>
internal static class HostSearch
{
    /// <summary>Opens HUMA's page in the Command Palette, with a text typed (or Start's search without the palette).</summary>
    public const string FindCommand = "huma.find";

    private static HumaSearchServer? _server;

    public static void Start(System.Windows.Threading.Dispatcher ui, IReadOnlyList<IHumaModule> started)
    {
        HumaSearch.AddSource("commands", () => HumaActions.Commands
            .Where(c => !c.Id.Equals(FindCommand, StringComparison.OrdinalIgnoreCase))
            .Select(c => new HumaFind("command:" + c.Id, c.Title, "", "", "command",
                () => HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = c.Id }))));
        HumaSearch.AddSource("settings", () => SettingsPages(started)
            .Select(p => new HumaFind("settings:" + p.Id, p.Title, Loc.Get("HumaSettingsTitle"), "", "settings", () => HumaSettings.Open(p.Id))));
        HumaSearch.AddSource("desktops", Desktops);

        HumaActions.Register(FindCommand, () => Loc.Get("HumaFindCommand"), Find);
        Huma.Core.Widgets.SoundCommands.Register();

        _server = new HumaSearchServer(ui, Texts);
        _server.Start();
    }

    public static void Stop()
    {
        _server?.Dispose();
        _server = null;
    }

    /// <summary>The settings window's sections, as it lists them (HDE's own first, then the modules').</summary>
    private static IEnumerable<(string Id, string Title)> SettingsPages(IReadOnlyList<IHumaModule> modules)
    {
        // Only the ids and titles are read: the pages' own settings and restart are never used here.
        foreach (var page in SettingsWindow.OwnPages(modules, new HostSettings(), () => { })) yield return (page.Id, page.Title);
        foreach (var module in modules)
        {
            IEnumerable<SettingsPage> pages;
            try { pages = module.SettingsPages().ToList(); }
            catch (Exception) { continue; }
            foreach (var page in pages) yield return (page.Id, page.Title);
        }
    }

    /// <summary>Each virtual desktop to go to (not the one in use), a new one, and Task View.</summary>
    private static IEnumerable<HumaFind> Desktops()
    {
        var desktops = VirtualDesktops.List();
        var current = VirtualDesktopControl.CurrentIndex(desktops);
        var kind = Loc.Get("HumaFindKindDesktop");
        for (var i = 0; i < desktops.Count; i++)
        {
            if (i == current) continue;
            var index = i;
            yield return new HumaFind($"desktop:{desktops[i].Id}", Loc.Format("HumaFindGoToDesktop", desktops[i].Name), "", "", "desktop",
                () => _ = VirtualDesktopControl.SwitchTo(index));
        }
        yield return new HumaFind("desktop:new", Loc.Get("WidgetDesktopsNew"), kind, "", "command", VirtualDesktopControl.New);
        yield return new HumaFind("desktop:taskview", Loc.Get("WidgetDesktopsTaskView"), kind, "", "command", VirtualDesktopControl.TaskView);
    }

    /// <summary>
    /// HUMA's page in the Command Palette with <paramref name="text"/> typed. Without the palette (or
    /// HUMA's extension): Start's search, which finds the same things, if the Start module is on.
    /// </summary>
    private static void Find(string? text)
    {
        if (CommandPalette.TryOpen(CommandPalette.HumaPage, text)) return;
        if (HumaActions.Offers("magicstart.search"))
            HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = "magicstart.search", Arguments = text });
        else Log.Error("Find in HUMA: neither the Command Palette with HUMA's extension nor the Start module is there");
    }

    /// <summary>The extension's words for HUMA's page, in HUMA's language.</summary>
    private static Dictionary<string, string> Texts() => new()
    {
        ["HumaTitle"] = Loc.Get("CmdPalHumaTitle"),
        ["HumaSubtitle"] = Loc.Get("CmdPalHumaSubtitle"),
        ["HumaPlaceholder"] = Loc.Get("CmdPalHumaPlaceholder"),
        ["HumaNoResults"] = Loc.Get("CmdPalHumaNoResults"),
        ["HumaFallback"] = Loc.Get("CmdPalHumaFallback"),
        ["HumaRun"] = Loc.Get("CmdPalHumaRun"),
        ["HumaNotRunning"] = Loc.Get("CmdPalHumaNotRunning"),
        ["HumaStart"] = Loc.Get("CmdPalHumaStart"),
    };
}
