using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Huma.Core;

/// <summary>
/// The Command Palette's extensions' commands, for HUMA's searches, through the palette bridge
/// (src/Huma.PaletteBridge, shipped in PaletteBridge\ next to Huma.exe): a program of its own that
/// HUMA starts the first time it's asked, which ends with HUMA (its input closes) or after a few
/// idle minutes, and is started again when needed. Nothing is asked if the palette isn't installed
/// and on, or the bridge isn't there.
/// </summary>
public static class PaletteExtensions
{
    private static readonly object Gate = new();
    private static Process? _bridge;
    private static int _seq;
    /// <summary>Requests waiting for their answer, with the bridge each was sent to: one that ends fails only its own.</summary>
    private static readonly ConcurrentDictionary<int, (TaskCompletionSource<BridgeResponse?> Answer, Process To)> Waiting = new();
    private static (long At, bool Dark, IReadOnlyList<BridgeItem> Items)? _listed;
    /// <summary>The extensions' own commands are asked again after this long (an extension may have changed them).</summary>
    private const long ListKeptFor = 60_000;

    /// <summary>The bridge program.</summary>
    public static string BridgePath => Path.Combine(AppContext.BaseDirectory, "PaletteBridge", "Huma.PaletteBridge.exe");

    /// <summary>The palette is installed and on, and the bridge ships with HUMA.</summary>
    public static bool Available => File.Exists(BridgePath) && CommandPalette.Available;

    /// <summary>Every extension's commands (and those on the lists they open), kept a minute. Empty if they can't be had.</summary>
    public static async Task<IReadOnlyList<BridgeItem>> ListAsync(bool dark)
    {
        lock (Gate)
        {
            if (_listed is { } kept && kept.Dark == dark && Environment.TickCount64 - kept.At < ListKeptFor) return kept.Items;
        }
        var answer = await AskAsync(new BridgeRequest { Op = "list", Dark = dark }, TimeSpan.FromSeconds(20));
        if (answer?.Items is not { } items) return Array.Empty<BridgeItem>();
        lock (Gate) _listed = (Environment.TickCount64, dark, items);
        return items;
    }

    /// <summary>What the extensions offer for <paramref name="text"/> (the palette's fallback commands).</summary>
    public static async Task<IReadOnlyList<BridgeItem>> FallbacksAsync(string text, bool dark)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<BridgeItem>();
        var answer = await AskAsync(new BridgeRequest { Op = "fallback", Text = text, Dark = dark }, TimeSpan.FromSeconds(5));
        return answer?.Items ?? (IReadOnlyList<BridgeItem>)Array.Empty<BridgeItem>();
    }

    /// <summary>
    /// Runs an item (a fallback as it was for <paramref name="text"/>): the extension does it, or, if
    /// it leads to a page, the palette opens on that page. False if it couldn't be run.
    /// </summary>
    public static async Task<bool> RunAsync(BridgeItem item, string? text)
    {
        var answer = await AskAsync(new BridgeRequest { Op = "invoke", Id = item.Id, Text = text }, TimeSpan.FromSeconds(15));
        if (answer is not { Ok: true }) return false;
        try
        {
            if (answer.Link is { Length: > 0 } link) Launch.Open(link);
            if (answer.Message is { Length: > 0 } message) HumaTray.ShowBalloon(message);
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Command Palette on an extension's page failed", ex);
        }
        return true;
    }

    private static async Task<BridgeResponse?> AskAsync(BridgeRequest request, TimeSpan timeout)
    {
        if (!Available) return null;
        var answer = new TaskCompletionSource<BridgeResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            lock (Gate)
            {
                var bridge = Bridge();
                if (bridge is null) return null;
                request.Seq = ++_seq;
                Waiting[request.Seq] = (answer, bridge);
                bridge.StandardInput.WriteLine(JsonSerializer.Serialize(request, BridgeProtocolJson.Default.BridgeRequest));
                bridge.StandardInput.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            Waiting.TryRemove(request.Seq, out _);
            return null; // it ended just now: started again next time
        }
        var done = await Task.WhenAny(answer.Task, Task.Delay(timeout));
        Waiting.TryRemove(request.Seq, out _);
        return done == answer.Task ? answer.Task.Result : null;
    }

    /// <summary>The bridge, started if it isn't running. Under <see cref="Gate"/>.</summary>
    private static Process? Bridge()
    {
        if (_bridge is { HasExited: false } running) return running;
        _bridge?.Dispose();
        _bridge = null;
        try
        {
            var start = new ProcessStartInfo(BridgePath, "--huma")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(BridgePath) ?? "",
            };
            var process = Process.Start(start);
            if (process is null) return null;
            _bridge = process;
            _ = Task.Run(() => ReadAnswers(process));
            _ = Task.Run(() => ReadNotes(process));
            return process;
        }
        catch (Exception ex)
        {
            Log.Error("The Command Palette bridge couldn't be started", ex);
            return null;
        }
    }

    private static void ReadAnswers(Process process)
    {
        try
        {
            while (process.StandardOutput.ReadLine() is { } line)
            {
                BridgeResponse? response;
                try { response = JsonSerializer.Deserialize(line, BridgeProtocolJson.Default.BridgeResponse); }
                catch (JsonException) { continue; }
                if (response is not null && Waiting.TryRemove(response.Seq, out var waiting)) waiting.Answer.TrySetResult(response);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
        // It ended: whoever is still waiting on it has no answer coming (a bridge started since answers its own).
        foreach (var (seq, waiting) in Waiting.ToList())
            if (waiting.To == process && Waiting.TryRemove(seq, out _)) waiting.Answer.TrySetResult(null);
    }

    /// <summary>What the bridge reports going wrong (an extension that didn't start), into HUMA's log.</summary>
    private static void ReadNotes(Process process)
    {
        try
        {
            while (process.StandardError.ReadLine() is { } line)
                if (line.Length > 0) Log.Error("Command Palette bridge: " + line);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
    }
}
