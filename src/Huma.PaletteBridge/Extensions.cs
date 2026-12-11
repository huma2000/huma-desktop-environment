using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Huma.Core;
using Microsoft.CommandPalette.Extensions;
using Windows.ApplicationModel.AppExtensions;
using Windows.Foundation.Collections;
using WinRT;

namespace Huma.PaletteBridge;

/// <summary>
/// The Command Palette's extensions, found and started as the palette does: Windows' app
/// extensions named "com.microsoft.commandpalette", each a COM class (its package manifest names
/// it) that gives an <see cref="IExtension"/>, whose commands provider HUMA asks. HUMA's own
/// extension is left out (its results are HUMA's already), and so are the extensions and fallback
/// commands turned off in the palette's settings.
/// </summary>
internal sealed class Extensions
{
    private const string CatalogName = "com.microsoft.commandpalette";
    /// <summary>HUMA's own extension's package (its results are HUMA's own).</summary>
    private const string OwnPackage = "Jardines.CommandPalette_";
    /// <summary>Longest wait for one extension to start, or to answer.</summary>
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(8), AnswerWait = TimeSpan.FromSeconds(3), FallbackWait = TimeSpan.FromMilliseconds(1500);

    /// <summary>A page with more than this is a catalogue (every icon of a font, say), not commands to search.</summary>
    private const int MostOnAPage = 150;

    private sealed class Provider
    {
        public required string Key { get; init; }
        public required string Name { get; init; }
        public required string Folder { get; init; }
        public required ICommandProvider Commands { get; init; }
        public required HashSet<string> FallbacksOff { get; init; }
        public IFallbackCommandItem[] Fallbacks { get; set; } = Array.Empty<IFallbackCommandItem>();
        /// <summary>One fallback query at a time: each sets the items' text.</summary>
        public SemaphoreSlim Busy { get; } = new(1, 1);
    }

    private readonly Lazy<List<Provider>> _providers;
    private readonly ConcurrentDictionary<string, (Provider Provider, ICommandItem Item, bool Fallback)> _items = new();

    public Extensions() => _providers = new Lazy<List<Provider>>(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Note(string text)
    {
        try { Console.Error.WriteLine(text); }
        catch (IOException) { }
    }

    public BridgeResponse Answer(BridgeRequest request) => request.Op switch
    {
        "list" => new BridgeResponse { Ok = true, Items = List(request.Dark) },
        "fallback" => new BridgeResponse { Ok = true, Items = Fallback(request.Text ?? "", request.Dark) },
        "invoke" when request.Id is { } id => Invoke(id, request.Text),
        _ => new BridgeResponse(),
    };

    // ------------------------------------------------------------ finding and starting them

    private List<Provider> Load()
    {
        var found = new List<Provider>();
        IReadOnlyList<AppExtension> all;
        try { all = AppExtensionCatalog.Open(CatalogName).FindAllAsync().AsTask().GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            Note($"The palette's extensions couldn't be listed: {ex.Message}");
            return found;
        }
        var settings = PaletteSettings();
        foreach (var extension in all)
        {
            try
            {
                var appId = extension.AppInfo.AppUserModelId;
                if (appId.StartsWith(OwnPackage, StringComparison.OrdinalIgnoreCase)) continue;
                var key = appId + "!" + extension.Id; // the palette's ID for it
                if (settings.TryGetValue(key, out var own) && !own.On) continue;
                var properties = extension.GetExtensionPropertiesAsync().AsTask().GetAwaiter().GetResult();
                if (ClassId(properties) is not { } classId) continue;
                var folder = "";
                try { folder = extension.Package.InstalledLocation.Path; }
                catch (Exception) { /* a package without a folder of its own: no icons from it */ }

                var start = Task.Run(() => Start(classId));
                if (!start.Wait(StartWait) || start.Result is not { } commands)
                {
                    Note($"The extension {key} didn't start");
                    continue;
                }
                var provider = new Provider
                {
                    Key = key,
                    Name = Safe(() => commands.DisplayName) is { Length: > 0 } shown ? shown : extension.DisplayName,
                    Folder = folder,
                    Commands = commands,
                    FallbacksOff = own.FallbacksOff ?? new HashSet<string>(),
                };
                var fallbacks = Task.Run(() => commands.FallbackCommands() ?? Array.Empty<IFallbackCommandItem>());
                if (fallbacks.Wait(AnswerWait)) provider.Fallbacks = fallbacks.Result;
                found.Add(provider);
            }
            catch (Exception ex)
            {
                Note($"An extension couldn't be started: {ex.Message}");
            }
        }
        return found;
    }

    /// <summary>The COM class an extension's manifest names: CmdPalProvider → Activation → CreateInstance's ClassId.</summary>
    private static Guid? ClassId(IPropertySet properties)
    {
        static IPropertySet? Sub(IPropertySet? set, string name) => set is not null && set.TryGetValue(name, out var v) ? v as IPropertySet : null;
        var provider = Sub(properties, "CmdPalProvider");
        if (Sub(provider, "SupportedInterfaces") is { } interfaces && !interfaces.ContainsKey("Commands")) return null;
        var create = Sub(Sub(provider, "Activation"), "CreateInstance");
        if (create is null) return null;
        foreach (var name in new[] { "@ClassId", "ClassId" })
            if (create.TryGetValue(name, out var value) && Guid.TryParse(value?.ToString(), out var id)) return id;
        return null;
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr result);

    /// <summary>Starts the extension's program (COM does) and asks it for its commands.</summary>
    private static ICommandProvider? Start(Guid classId)
    {
        var iid = GuidGenerator.GetIID(typeof(IExtension));
        if (CoCreateInstance(ref classId, IntPtr.Zero, 4 /* CLSCTX_LOCAL_SERVER */, ref iid, out var pointer) != 0 || pointer == IntPtr.Zero) return null;
        try
        {
            var extension = MarshalInterface<IExtension>.FromAbi(pointer);
            return extension.GetProvider(ProviderType.Commands) as ICommandProvider;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>
    /// The palette's own settings for each extension (by its ID): turned on, and its fallback
    /// commands turned off. Read-only; nothing there is changed.
    /// </summary>
    private static Dictionary<string, (bool On, HashSet<string>? FallbacksOff)> PaletteSettings()
    {
        var found = new Dictionary<string, (bool, HashSet<string>?)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            var folder = Directory.Exists(packages) ? Directory.EnumerateDirectories(packages, "Microsoft.CommandPalette_*").FirstOrDefault() : null;
            var file = folder is null ? null : Path.Combine(folder, "LocalState", "settings.json");
            if (file is null || !File.Exists(file)) return found;
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (!doc.RootElement.TryGetProperty("ProviderSettings", out var providers) || providers.ValueKind != JsonValueKind.Object) return found;
            foreach (var p in providers.EnumerateObject())
            {
                var on = !(p.Value.TryGetProperty("IsEnabled", out var e) && e.ValueKind == JsonValueKind.False);
                var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (p.Value.TryGetProperty("FallbackCommands", out var f) && f.ValueKind == JsonValueKind.Object)
                    foreach (var fb in f.EnumerateObject())
                        if (fb.Value.TryGetProperty("IsEnabled", out var fe) && fe.ValueKind == JsonValueKind.False) off.Add(fb.Name);
                found[p.Name] = (on, off);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Note($"The palette's settings couldn't be read: {ex.Message}");
        }
        return found;
    }

    // ------------------------------------------------------------ asking them

    /// <summary>
    /// Every extension's own commands (the palette's top level), and those on the lists they open
    /// (one level down: "Switch to desktop 3" in Virtual Desktops' page), asked of all at once. Pages
    /// that search as text is typed are left as they are (opened in the palette).
    /// </summary>
    private List<BridgeItem> List(bool dark)
    {
        var asks = _providers.Value.Select(p => (Provider: p, Task: Task.Run(() =>
        {
            var found = new List<(ICommandItem Item, string Place, string? Page)>();
            var i = 0;
            foreach (var item in p.Commands.TopLevelCommands() ?? Array.Empty<ICommandItem>())
            {
                i++;
                found.Add((item, "#" + i, null));
                // A list of commands, not a gallery (icons, pictures) or a catalogue: those stay in the palette.
                if (Safe(() => item.Command) is IListPage list and not IDynamicListPage && Safe(() => list.GridProperties) is null
                    && Safe(() => list.GetItems()) is { Length: <= MostOnAPage } inside)
                {
                    var pageName = Safe(() => item.Title) ?? Safe(() => list.Name);
                    var j = 0;
                    foreach (var inner in inside)
                    {
                        j++;
                        found.Add((inner, $"#{i}/{j}", pageName));
                    }
                }
            }
            return found;
        }))).ToList();
        var deadline = Environment.TickCount64 + (long)AnswerWait.TotalMilliseconds;
        var items = new List<BridgeItem>();
        foreach (var (provider, task) in asks)
        {
            if (!task.Wait(TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64))) || task.IsFaulted) continue;
            foreach (var (item, place, page) in task.Result)
            {
                if (Describe(provider, item, place, dark, fallback: false) is not { } found) continue;
                if (found.Subtitle.Length == 0 && page is not null && page != found.Title) found.Subtitle = page;
                items.Add(found);
            }
        }
        return items;
    }

    /// <summary>What the extensions' fallback commands offer for <paramref name="text"/> (each told the text, then asked its title).</summary>
    private List<BridgeItem> Fallback(string text, bool dark)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<BridgeItem>();
        var asks = _providers.Value.Where(p => p.Fallbacks.Length > 0).Select(p => Task.Run(() =>
        {
            var items = new List<BridgeItem>();
            if (!p.Busy.Wait(FallbackWait)) return items;
            try
            {
                var i = 0;
                foreach (var fallback in p.Fallbacks)
                {
                    i++;
                    var id = Safe(() => fallback.Command?.Id) ?? "";
                    if (id.Length > 0 && p.FallbacksOff.Contains(id)) continue;
                    try { fallback.FallbackHandler?.UpdateQuery(text); }
                    catch (Exception) { continue; }
                    if (Describe(p, fallback, "fb#" + i, dark, fallback: true) is { } found) items.Add(found);
                }
            }
            finally
            {
                p.Busy.Release();
            }
            return items;
        })).ToList();
        var deadline = Environment.TickCount64 + (long)FallbackWait.TotalMilliseconds;
        var all = new List<BridgeItem>();
        foreach (var task in asks)
            if (task.Wait(TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64))) && !task.IsFaulted) all.AddRange(task.Result);
        return all;
    }

    /// <summary>An item as HUMA shows it, kept to be run by its ID; null if it has no title (a fallback with nothing to offer).</summary>
    private BridgeItem? Describe(Provider provider, ICommandItem item, string place, bool dark, bool fallback)
    {
        var title = Safe(() => item.Title);
        var command = Safe(() => item.Command);
        if (string.IsNullOrWhiteSpace(title) || command is null) return null;
        var commandId = Safe(() => command.Id);
        var id = provider.Key + "|" + (fallback ? "fb|" : "") + (string.IsNullOrEmpty(commandId) ? place : commandId);
        _items[id] = (provider, item, fallback);
        var (glyph, path) = Icon(Safe(() => item.Icon) ?? Safe(() => command.Icon), provider.Folder, dark);
        return new BridgeItem
        {
            Id = id,
            Title = title.Trim(),
            Subtitle = Safe(() => item.Subtitle)?.Trim() ?? "",
            Extension = provider.Name,
            Glyph = glyph,
            IconPath = path,
            Page = command is IPage,
        };
    }

    /// <summary>Runs an item: a command is invoked here; a page (or a command leading to one) is opened in the palette.</summary>
    private BridgeResponse Invoke(string id, string? text)
    {
        if (!_items.TryGetValue(id, out var known)) return new BridgeResponse();
        var (provider, item, fallback) = known;
        var run = Task.Run(() =>
        {
            if (fallback && !string.IsNullOrWhiteSpace(text)) (item as IFallbackCommandItem)?.FallbackHandler?.UpdateQuery(text);
            var command = item.Command;
            if (command is IPage page)
                return new BridgeResponse { Ok = true, Link = Link(provider.Key, page.Id, page is IDynamicListPage ? text : null) };
            if (command is not IInvokableCommand invokable) return new BridgeResponse();
            var result = invokable.Invoke(item);
            var response = new BridgeResponse { Ok = true };
            switch (result?.Kind)
            {
                case CommandResultKind.GoToPage when result.Args is IGoToPageArgs to:
                    response.Link = Link(provider.Key, to.PageId, null);
                    break;
                case CommandResultKind.ShowToast when result.Args is IToastArgs toast:
                    response.Message = toast.Message;
                    break;
            }
            return response;
        });
        return run.Wait(TimeSpan.FromSeconds(10)) && !run.IsFaulted ? run.Result : new BridgeResponse();
    }

    /// <summary>The link that opens the palette on an extension's page (as HUMA opens its own), with text typed.</summary>
    internal static string Link(string provider, string page, string? text)
    {
        var link = $"x-cmdpal://commands/{Uri.EscapeDataString(provider)}/{Uri.EscapeDataString(page)}";
        return string.IsNullOrWhiteSpace(text) ? link : link + "?query=" + Uri.EscapeDataString(text);
    }

    /// <summary>
    /// An icon as HUMA can show it: a glyph (Segoe Fluent Icons, or an emoji), or a file (a path,
    /// or "ms-appx:///" in the extension's package). Pictures sent as data aren't (null, null).
    /// </summary>
    private static (string? Glyph, string? Path) Icon(IIconInfo? info, string folder, bool dark)
    {
        var data = dark ? Safe(() => info?.Dark) ?? Safe(() => info?.Light) : Safe(() => info?.Light) ?? Safe(() => info?.Dark);
        var text = Safe(() => data?.Icon);
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        if (text.StartsWith("ms-appx:///", StringComparison.OrdinalIgnoreCase))
        {
            if (folder.Length == 0) return (null, null);
            var file = System.IO.Path.Combine(folder, Uri.UnescapeDataString(text["ms-appx:///".Length..]).Replace('/', '\\'));
            return File.Exists(file) ? (null, file) : (null, null);
        }
        if (System.IO.Path.IsPathFullyQualified(text)) return File.Exists(text) ? (null, text) : (null, null);
        return text.Length <= 4 && !text.Contains(':') ? (text, null) : (null, null);
    }

    /// <summary>Asks an extension something; null if it fails (it may have ended).</summary>
    private static T? Safe<T>(Func<T?> ask) where T : class
    {
        try { return ask(); }
        catch (Exception) { return null; }
    }
}
