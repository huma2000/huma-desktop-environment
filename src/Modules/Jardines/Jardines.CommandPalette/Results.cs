using System.Diagnostics;
using Jardines.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Win32;

namespace Jardines.CommandPalette;

/// <summary>Turns Jardines' answers into the palette's list items, with their commands.</summary>
internal static class Results
{
    public static IListItem[] Items(List<SearchHit> hits)
    {
        var paths = hits.Select(h => h.Path).ToList();
        return hits.Select(h => (IListItem)new ListItem(new OpenItem(h))
        {
            Title = h.Name,
            Subtitle = h.Where,
            Icon = IconOf(h.Path),
            MoreCommands = MoreCommands(h, paths),
        }).ToArray();
    }

    public static IContextItem[] MoreCommands(SearchHit hit, List<string> shown)
    {
        var more = new List<IContextItem>
        {
            new CommandContextItem(new RevealItem(hit)),
            new CommandContextItem(new QuickLookItem(hit, shown)),
        };
        if (!IsShellItem(hit.Path))
        {
            more.Add(new CommandContextItem(new ShowFileInFolderCommand(hit.Path) { Name = Texts.Get("OpenLocation") }));
            more.Add(new CommandContextItem(new CopyPathCommand(hit.Path) { Name = Texts.Get("CopyPath") }));
        }
        return more.ToArray();
    }

    /// <summary>Its icon, or its thumbnail, as File Explorer shows it (the palette draws shell icons for "|ShellItemIcon|" paths).</summary>
    public static IconInfo IconOf(string path) => new($"|ShellItemIcon|v1;{path.Length}:{path}");

    /// <summary>The Recycle Bin, This PC…: kept by Jardines as "::{CLSID}".</summary>
    public static bool IsShellItem(string path) => path.StartsWith("::", StringComparison.Ordinal);

    /// <summary>One line when Jardines doesn't answer: starting it is the only thing to do.</summary>
    public static IListItem NotRunning() => new ListItem(new StartJardines())
    {
        Title = Texts.Get("NotRunning"),
        Subtitle = Texts.Get("StartJardines"),
        Icon = Texts.AppIcon,
    };
}

/// <summary>Talking to the running Jardines.</summary>
internal static class Jardines
{
    private static int _processId;

    /// <summary>Results for the text; null if Jardines isn't running (or didn't answer).</summary>
    public static async Task<List<SearchHit>?> SearchAsync(string text, int max, CancellationToken cancel)
    {
        if (!Running) return null;
        var answer = await SearchProtocol.AskAsync(new SearchRequest { Op = "search", Text = text, Max = max }, TimeSpan.FromSeconds(3), cancel);
        return answer?.Ok == true ? answer.Results ?? [] : null;
    }

    /// <summary>Jardines' pipe is there (asking for a pipe that isn't would wait for the whole time-out).</summary>
    public static bool Running => File.Exists(@"\\.\pipe\" + SearchProtocol.PipeName);

    /// <summary>Hands Jardines something to do on screen, letting its window come to the front.</summary>
    public static void Ask(SearchRequest request)
    {
        if (_processId == 0)
            _processId = SearchProtocol.AskAsync(new SearchRequest { Op = "hello" }, TimeSpan.FromSeconds(2)).GetAwaiter().GetResult()?.ProcessId ?? 0;
        if (_processId != 0) AllowSetForegroundWindow(_processId);
        _ = SearchProtocol.AskAsync(request, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Where HUMA is installed: it writes this when it starts (HKCU\Software\HUMA; Jardines 0.19 and
    /// older wrote HKCU\Software\Jardines). Only ever Huma.exe or Jardines.exe, a full path.
    /// </summary>
    public static string? ExePath() => ExePath(@"Software\HUMA") ?? ExePath(@"Software\Jardines");

    private static string? ExePath(string keyName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyName);
        return key?.GetValue("ExePath") as string is { } path && Path.IsPathFullyQualified(path)
            && Path.GetFileName(path) is { } name
            && (name.Equals("Huma.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("Jardines.exe", StringComparison.OrdinalIgnoreCase))
            && File.Exists(path)
            ? path : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

internal sealed partial class OpenItem : InvokableCommand
{
    private readonly SearchHit _hit;

    public OpenItem(SearchHit hit)
    {
        _hit = hit;
        Name = Texts.Get("Open");
    }

    public override ICommandResult Invoke()
    {
        try
        {
            var target = Results.IsShellItem(_hit.Path) ? "shell:" + _hit.Path : _hit.Path;
            using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { }
            // Counted for "sort by times opened", as when it's opened from a garden.
            _ = SearchProtocol.AskAsync(new SearchRequest { Op = "opened", Path = _hit.Path }, TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            ExtensionHost.LogMessage($"Opening {_hit.Path} failed: {ex.Message}");
        }
        return CommandResult.Dismiss();
    }
}

internal sealed partial class RevealItem : InvokableCommand
{
    private readonly SearchHit _hit;

    public RevealItem(SearchHit hit)
    {
        _hit = hit;
        Name = Texts.Get("Reveal");
        Icon = new IconInfo("\uE8A7"); // OpenInNewWindow
    }

    public override ICommandResult Invoke()
    {
        Jardines.Ask(new SearchRequest { Op = "reveal", Path = _hit.Path, Garden = _hit.Garden, Tab = _hit.Tab });
        return CommandResult.Dismiss();
    }
}

internal sealed partial class QuickLookItem : InvokableCommand
{
    private readonly SearchHit _hit;
    private readonly List<string> _shown;

    public QuickLookItem(SearchHit hit, List<string> shown)
    {
        _hit = hit;
        _shown = shown;
        Name = Texts.Get("QuickLook");
        Icon = new IconInfo("\uE890"); // View
    }

    public override ICommandResult Invoke()
    {
        Jardines.Ask(new SearchRequest { Op = "quicklook", Path = _hit.Path, Paths = _shown });
        return CommandResult.Dismiss();
    }
}

internal sealed partial class StartJardines : InvokableCommand
{
    public StartJardines()
    {
        Name = Texts.Get("StartJardines");
        Icon = Texts.AppIcon;
    }

    public override ICommandResult Invoke()
    {
        if (Jardines.ExePath() is { } exe)
        {
            try { using var _ = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
            catch (Exception ex) { ExtensionHost.LogMessage($"Starting Jardines failed: {ex.Message}"); }
        }
        return CommandResult.Dismiss();
    }
}
