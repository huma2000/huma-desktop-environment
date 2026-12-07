using System.Diagnostics;
using System.Windows.Threading;

namespace Jardines.Services;

/// <summary>
/// Lets another process (the installer) ask the running Jardines to close the normal way, which
/// brings hidden icons back on screen first. Used by <c>Jardines.exe --exit</c> and
/// <c>--uninstall</c>, which the installer runs before replacing or removing the program's files.
/// </summary>
public static class InstanceControl
{
    /// <summary>Set by <c>--exit</c>; the running Jardines waits on it.</summary>
    private const string ExitEventName = @"Local\Jardines.Exit";
    /// <summary>Set when Jardines is started again while it runs (e.g. from the Start menu): it opens its settings.</summary>
    private const string ShowEventName = @"Local\Jardines.Show";
    /// <summary>Set by <c>Jardines.exe --setup</c> while Jardines runs: it opens the setup wizard.</summary>
    private const string SetupEventName = @"Local\Jardines.Setup";
    /// <summary>Set by <c>Jardines.exe --rule "path"</c> (Windows' right-click menu) while Jardines runs; the path is in <see cref="RuleRequestFile"/>.</summary>
    private const string RuleEventName = @"Local\Jardines.Rule";

    private static EventWaitHandle? _exitEvent, _showEvent, _setupEvent, _ruleEvent;
    private static RegisteredWaitHandle? _registration, _showRegistration, _setupRegistration, _ruleRegistration;

    private static string RuleRequestFile => System.IO.Path.Combine(new ConfigStore().Folder, "rule-request.txt");

    /// <summary>
    /// In the running Jardines: close when asked to, open the settings when started again, and open
    /// the setup wizard when started again with <c>--setup</c> (all on the UI thread).
    /// </summary>
    public static void Listen(Dispatcher dispatcher, Action exit, Action show, Action setup, Action<string> rule)
    {
        _ruleEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RuleEventName);
        _ruleRegistration = ThreadPool.RegisterWaitForSingleObject(_ruleEvent, (_, _) =>
        {
            if (TakeRuleRequest() is { } path) dispatcher.InvokeAsync(() => rule(path));
        }, null, Timeout.Infinite, executeOnlyOnce: false);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _registration = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => dispatcher.InvokeAsync(exit), null, Timeout.Infinite, executeOnlyOnce: true);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => dispatcher.InvokeAsync(show), null, Timeout.Infinite, executeOnlyOnce: false);
        _setupEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SetupEventName);
        _setupRegistration = ThreadPool.RegisterWaitForSingleObject(_setupEvent,
            (_, _) => dispatcher.InvokeAsync(setup), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static void StopListening()
    {
        _registration?.Unregister(null);
        _showRegistration?.Unregister(null);
        _setupRegistration?.Unregister(null);
        _ruleRegistration?.Unregister(null);
        _labelRegistration?.Unregister(null);
        _labelEvent?.Dispose();
        _ruleEvent?.Dispose();
        _exitEvent?.Dispose();
        _showEvent?.Dispose();
        _setupEvent?.Dispose();
    }

    /// <summary>
    /// Started while Jardines already runs: ask it to show its settings (or, with
    /// <paramref name="setup"/>, its setup wizard). This process was just started by the user, so it
    /// may hand the foreground on to the running one.
    /// </summary>
    public static void RequestShow(bool setup = false)
    {
        if (!EventWaitHandle.TryOpenExisting(setup ? SetupEventName : ShowEventName, out var show)) return;
        AllowSetForegroundWindow(-1); // ASFW_ANY
        using (show) show.Set();
    }

    /// <summary>Started from "Always put files like this…" while Jardines runs: hand it the item.</summary>
    public static void RequestRule(string path)
    {
        if (!EventWaitHandle.TryOpenExisting(RuleEventName, out var rule)) return;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RuleRequestFile)!);
            System.IO.File.WriteAllText(RuleRequestFile, path);
        }
        catch (Exception ex)
        {
            Log.Error("Handing the item to the running Jardines failed", ex);
            rule.Dispose();
            return;
        }
        AllowSetForegroundWindow(-1); // ASFW_ANY: its dialog may come to the front
        using (rule) rule.Set();
    }

    private static string? TakeRuleRequest()
    {
        try
        {
            if (!System.IO.File.Exists(RuleRequestFile)) return null;
            var path = System.IO.File.ReadAllText(RuleRequestFile).Trim();
            System.IO.File.Delete(RuleRequestFile);
            return path.Length > 0 ? path : null;
        }
        catch (Exception ex)
        {
            Log.Error("Reading the item handed over by the menu failed", ex);
            return null;
        }
    }

    // ------------------------------------------------------------ labels from Windows' menu

    /// <summary>Set by <c>Jardines.exe --label red "path"</c>; the requests are files in <see cref="RequestFolder"/>.</summary>
    private const string LabelEventName = @"Local\Jardines.Label";
    private static EventWaitHandle? _labelEvent;
    private static RegisteredWaitHandle? _labelRegistration;

    /// <summary>
    /// One file per request: Windows starts Jardines once for each selected item, all at the same
    /// moment, so they can't share one file.
    /// </summary>
    private static string RequestFolder => System.IO.Path.Combine(new ConfigStore().Folder, "requests");

    /// <summary>The label and path after <c>--label</c>, if any (<c>--label red "C:\…\file.txt"</c>).</summary>
    public static (Models.ItemLabel Label, string Path)? LabelArgument(string[] args)
    {
        var i = Array.IndexOf(args, "--label");
        if (i < 0 || i + 2 >= args.Length || string.IsNullOrWhiteSpace(args[i + 2])) return null;
        return ItemLabels.Parse(args[i + 1]) is { } label ? (label, args[i + 2]) : null;
    }

    /// <summary>
    /// Hands a label to the running Jardines (or to the one starting: it takes waiting requests once
    /// it's up, so none is lost while it starts).
    /// </summary>
    public static void RequestLabel(Models.ItemLabel label, string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(RequestFolder);
            var file = System.IO.Path.Combine(RequestFolder, $"label-{Guid.NewGuid():N}.txt");
            System.IO.File.WriteAllText(file + ".tmp", label + "\n" + path);
            System.IO.File.Move(file + ".tmp", file);
        }
        catch (Exception ex)
        {
            Log.Error("Handing the label to the running Jardines failed", ex);
            return;
        }
        if (EventWaitHandle.TryOpenExisting(LabelEventName, out var signal))
            using (signal) signal.Set();
    }

    /// <summary>The labels waiting to be given (each request is taken once).</summary>
    public static List<(Models.ItemLabel Label, string Path)> TakeLabelRequests()
    {
        var requests = new List<(Models.ItemLabel, string)>();
        try
        {
            if (!System.IO.Directory.Exists(RequestFolder)) return requests;
            foreach (var file in System.IO.Directory.GetFiles(RequestFolder, "label-*.txt"))
            {
                try
                {
                    var lines = System.IO.File.ReadAllText(file).Split('\n', 2);
                    System.IO.File.Delete(file);
                    if (lines.Length == 2 && ItemLabels.Parse(lines[0].Trim()) is { } label && lines[1].Trim() is { Length: > 0 } path)
                        requests.Add((label, path));
                }
                catch (Exception ex)
                {
                    Log.Error($"Reading the label request {file} failed", ex);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the label requests failed", ex);
        }
        return requests;
    }

    /// <summary>In the running Jardines: give the labels asked for from Windows' menu (on the UI thread), now and whenever asked.</summary>
    public static void ListenForLabels(Dispatcher dispatcher, Action<List<(Models.ItemLabel Label, string Path)>> apply)
    {
        _labelEvent = new EventWaitHandle(false, EventResetMode.AutoReset, LabelEventName);
        _labelRegistration = ThreadPool.RegisterWaitForSingleObject(_labelEvent, (_, _) =>
        {
            Thread.Sleep(150); // the other items of the same selection arrive together: take them at once
            if (TakeLabelRequests() is { Count: > 0 } requests) dispatcher.InvokeAsync(() => apply(requests));
        }, null, Timeout.Infinite, executeOnlyOnce: false);
        if (TakeLabelRequests() is { Count: > 0 } waiting) dispatcher.InvokeAsync(() => apply(waiting));
    }

    /// <summary>The path after <c>--rule</c>, if any.</summary>
    public static string? RuleArgument(string[] args)
    {
        var i = Array.IndexOf(args, "--rule");
        return i >= 0 && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) ? args[i + 1] : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// <c>--exit</c>: asks the running Jardines to close and waits until it and its watchdog are gone
    /// (their files are in use until then). Returns quietly if Jardines isn't running.
    /// </summary>
    public static void RequestExit(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
        {
            using (exit) exit.Set();
            while (DateTime.UtcNow < deadline && Mutex.TryOpenExisting(Program.InstanceMutexName, out var running))
            {
                running.Dispose();
                Thread.Sleep(200);
            }
        }

        // The watchdog leaves a moment after Jardines does.
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                if (other.Id == self.Id) continue;
                var left = deadline - DateTime.UtcNow;
                try
                {
                    if (left > TimeSpan.Zero) other.WaitForExit(left);
                }
                catch (Exception)
                {
                    // Belongs to another user, or already gone.
                }
            }
        }
    }

    /// <summary>
    /// <c>--uninstall</c>: closes Jardines (bringing hidden icons back) and removes what it set up for
    /// this user outside its own folder: the "start with Windows" entry. Settings in %APPDATA% stay,
    /// so reinstalling picks up where the user left off.
    /// </summary>
    public static void Uninstall()
    {
        RequestExit(TimeSpan.FromSeconds(20));
        try { StartupRegistration.Set(false); }
        catch (Exception ex) { Log.Error("Removing the start-with-Windows entry failed", ex); }
        ShellMenuEntries.Remove();
        PowerToys.RemoveForUninstall();
    }
}
