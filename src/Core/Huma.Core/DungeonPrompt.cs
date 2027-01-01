using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Native;
using P = Huma.Core.DungeonProtocol;

namespace Huma.Core;

/// <summary>
/// Magic dungeons' prompt, in HDE's theme. <see cref="Ask"/>: a locked program's key, typed or by
/// Windows Hello (started at once where this account has it), for its launcher or the guard, as one
/// line on the output. <see cref="Approve"/>: this account's Windows Hello allowed, by the master
/// password. <see cref="FreeAll"/>: every locked program set free before HDE is uninstalled. The
/// password itself is checked by the guard, never here.
/// </summary>
public sealed class DungeonPrompt : Window
{
    private readonly PasswordBox _box = new() { Padding = new Thickness(4), Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _said = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _ok = new() { MinWidth = 90, Padding = new Thickness(8, 3, 8, 3), IsDefault = true };
    private readonly Button _hello = new() { Content = Loc.Get("DungeonHello"), MinWidth = 110, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly Button _cancel = new() { Content = Loc.Get("HumaCancel"), MinWidth = 90, Padding = new Thickness(8, 3, 8, 3), IsCancel = true };
    private readonly DispatcherTimer _countdown = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _wait;
    /// <summary>What a secret line (typed or Hello's) is given to.</summary>
    private Func<string, Task> _submit = _ => Task.CompletedTask;
    /// <summary>A hidden program's prompt can only be put away, until it's answered (or no longer needed).</summary>
    private bool _keep;

    /// <summary>What's sent: a secret line (asking), or the master password (approving).</summary>
    public string? Answer { get; private set; }

    private DungeonPrompt(string heading, string? detail, string? program, string label)
    {
        Title = Loc.Get("DungeonTitle");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = true; // it may come up behind: it's found in the taskbar
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");

        var top = new DockPanel();
        if (program is not null)
        {
            var icon = new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(icon, Dock.Left);
            top.Children.Add(icon);
            _ = SetIconAsync(icon, program);
        }
        var words = new StackPanel();
        var title = new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeLarge");
        words.Children.Add(title);
        if (detail is not null) words.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) });
        top.Children.Add(words);

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(top);
        var name = new TextBlock { Text = label, Margin = new Thickness(0, 14, 0, 0), Opacity = 0.85 };
        panel.Children.Add(name);
        if (label.Length == 0) name.Visibility = _box.Visibility = Visibility.Collapsed; // only something to say
        _box.Margin = new Thickness(0, 4, 0, 0);
        _box.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        _box.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        _box.SetResourceReference(PasswordBox.CaretBrushProperty, "Huma.MenuForeground");
        _box.SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
        System.Windows.Automation.AutomationProperties.SetName(_box, label);
        panel.Children.Add(_box);
        _said.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Error");
        panel.Children.Add(_said);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        _ok.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(_hello);
        buttons.Children.Add(_ok);
        buttons.Children.Add(_cancel);
        panel.Children.Add(buttons);
        Content = panel;

        _countdown.Tick += (_, _) => Count();
        Loaded += (_, _) =>
        {
            Activate();
            _box.Focus();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _countdown.Stop();
        };
        Closing += (_, e) =>
        {
            if (!_keep) return;
            e.Cancel = true;
            WindowState = WindowState.Minimized;
        };
    }

    private static async Task SetIconAsync(Image icon, string program)
    {
        // The window is built before its dispatcher runs, so the await may come back elsewhere.
        try
        {
            var source = await InstalledApps.ItemIconAsync(program, 48);
            await icon.Dispatcher.InvokeAsync(() => icon.Source = source);
        }
        catch (Exception ex) { Log.Error("The locked program's icon", ex); }
    }

    private void Say(string? text)
    {
        _said.Text = text ?? "";
        _said.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"Wait 45 s before trying again", or "Wait 14 min 20 s…" (a wrong one can make it wait up to a quarter of an hour).</summary>
    public static string WaitText(int seconds) => string.Format(Loc.Get("DungeonWait"), WaitLength(seconds));

    /// <summary>"45 s", "2 min", "14 min 20 s".</summary>
    public static string WaitLength(int seconds) =>
        seconds < 60 ? $"{seconds} s" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s";

    /// <summary>Open can't be used for <paramref name="seconds"/>; typing can.</summary>
    private void WaitFor(int seconds)
    {
        _wait = seconds;
        if (_wait <= 0) return;
        _ok.IsEnabled = false;
        Count(first: true);
        _countdown.Start();
    }

    private void Count(bool first = false)
    {
        if (!first) _wait--;
        if (_wait > 0)
        {
            Say(Loc.Get("DungeonWrong") + " " + WaitText(_wait));
            return;
        }
        _countdown.Stop();
        _ok.IsEnabled = true;
        Say(Loc.Get("DungeonWrong"));
    }

    // ------------------------------------------------------------ asking for a locked program

    /// <summary>
    /// <c>--dungeon-ask "&lt;program&gt;" [--again &lt;seconds&gt;]</c>: the key's line on the output (exit 0),
    /// or nothing (exit 1) if the user gave up.
    /// </summary>
    public static int Ask(string[] args)
    {
        var at = Array.IndexOf(args, P.AskOption);
        if (at < 0 || at + 1 >= args.Length) return 2;
        var program = args[at + 1];
        var againAt = Array.IndexOf(args, P.AgainOption);
        int? again = againAt >= 0 && againAt + 1 < args.Length && int.TryParse(args[againAt + 1], out var seconds) ? seconds : null;
        var salt = HelloSalt();

        var prompt = new DungeonPrompt(string.Format(Loc.Get("DungeonLocked"), Path.GetFileNameWithoutExtension(program)), program, program, Loc.Get("DungeonPassword"));
        prompt._submit = line =>
        {
            prompt.Answer = line;
            prompt.DialogResult = true;
            return Task.CompletedTask;
        };
        prompt.ForKey(salt, helloAtOnce: again is null); // not after a wrong try: Hello may be what failed
        if (again is { } wait) prompt.WaitFor(wait);
        if (again is not null && again <= 0) prompt.Say(Loc.Get("DungeonWrong"));

        if (prompt.ShowDialog() != true || prompt.Answer is null) return 1;
        using var output = Console.OpenStandardOutput();
        output.Write(System.Text.Encoding.UTF8.GetBytes(prompt.Answer + "\n"));
        output.Flush();
        return 0;
    }

    /// <summary>Open (and Windows Hello, where this account has it: at once if <paramref name="helloAtOnce"/>, as Windows' own sign-in does) give their line to <see cref="_submit"/>.</summary>
    private void ForKey(byte[]? salt, bool helloAtOnce)
    {
        _ok.Content = Loc.Get("DungeonOpen");
        _ok.Click += async (_, _) =>
        {
            if (_box.Password.Length == 0) return;
            await Submit(P.Line(P.Secret, P.Password, _box.Password).TrimEnd('\n'));
        };
        if (salt is null) return;
        _hello.Visibility = Visibility.Visible;
        _hello.Click += async (_, _) => await UseHelloAsync(salt);
        if (helloAtOnce) Loaded += async (_, _) => await UseHelloAsync(salt);
    }

    /// <summary>
    /// One answer at a time: a password typed while Windows Hello is still asking (or the other way
    /// round) waits its turn, never talking to the guard on the same pipe at once. Nothing once closed.
    /// </summary>
    private async Task Submit(string line)
    {
        if (_busy || _closed) return;
        _busy = true;
        try { await _submit(line); }
        finally { _busy = false; }
    }

    private bool _busy, _closed;

    private async Task UseHelloAsync(byte[] salt)
    {
        _hello.IsEnabled = false;
        Say(Loc.Get("DungeonHelloAsking"));
        var (outcome, signature) = await Task.Run(() => HelloKey.Sign(salt));
        _hello.IsEnabled = true;
        if (outcome == HelloKey.Outcome.Signed && signature is not null)
        {
            Say(null);
            await Submit(P.Line(P.Secret, P.Hello, Convert.ToBase64String(signature)).TrimEnd('\n'));
            return;
        }
        Say(outcome == HelloKey.Outcome.Cancelled ? null : Loc.Get("DungeonHelloFailed"));
        Activate();
        _box.Focus();
    }

    /// <summary>What this account's Windows Hello signs, from the guard; null if it has none (or the guard didn't answer).</summary>
    private static byte[]? HelloSalt()
    {
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.HelloSalt);
            return P.Read(pipe) is (P.Ok, [var salt]) ? Convert.FromBase64String(salt) : null;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or FormatException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // ------------------------------------------------------------ a request that asks for the password

    /// <summary>
    /// The secret for a request the guard has answered <see cref="P.Ask"/> on <paramref name="pipe"/>
    /// (locking a program, setting it free): asked until it's right (Done), the user gives up (neither),
    /// or the guard says why not (Why). <paramref name="owner"/>: the window it belongs to.
    /// </summary>
    /// <remarks>Uninstalling (<see cref="FreeAll"/>) asks with its own <paramref name="detail"/>, field <paramref name="label"/>,
    /// <paramref name="wrong"/> text and <paramref name="act"/> button.</remarks>
    public static (bool Done, string? Why) Converse(Stream pipe, string heading, string? program, Window? owner,
        string? detail = null, string? label = null, string? wrong = null, string? act = null)
    {
        var prompt = new DungeonPrompt(heading, detail ?? program, program, label ?? Loc.Get("DungeonPassword"));
        if (owner is not null)
        {
            prompt.Owner = owner;
            prompt.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            prompt.Topmost = false;
            prompt.ShowInTaskbar = false;
        }
        string? why = null;
        prompt._submit = async line =>
        {
            prompt._ok.IsEnabled = false;
            var answer = await Task.Run(() =>
            {
                try
                {
                    if (P.Parse(line) is not var (verb, fields)) return null;
                    P.Write(pipe, verb, fields);
                    return P.Read(pipe);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException) { return null; }
            });
            prompt._ok.IsEnabled = true;
            if (prompt._closed) return; // given up meanwhile
            switch (answer)
            {
                case (P.Ok, _):
                    prompt.DialogResult = true;
                    return;
                case (P.Wrong, var wait):
                    prompt._box.Clear();
                    prompt.WaitFor(wait is [var s] && int.TryParse(s, out var seconds) ? seconds : 0);
                    if (prompt._wait <= 0) prompt.Say(wrong ?? Loc.Get("DungeonWrong"));
                    prompt._box.Focus();
                    return;
                case (P.No, [var reason]):
                    why = reason;
                    break;
                case (P.Busy, var open):
                    why = string.Format(Loc.Get("DungeonFreeAllBusy"), Names(open));
                    break;
                default:
                    why = Loc.Get("DungeonNoGuard");
                    break;
            }
            prompt.DialogResult = false;
        };
        prompt.ForKey(HelloSalt(), helloAtOnce: false);
        if (act is not null) prompt._ok.Content = act;
        var done = prompt.ShowDialog() == true;
        return (done, why);
    }

    // ------------------------------------------------------------ uninstalling HDE

    /// <summary>
    /// <c>--dungeon-free-all</c>, from the installer before HDE is uninstalled: every locked program set
    /// free (0), or 1 and the uninstall stops, as without the guard nothing locked could be opened
    /// again. Open ones are named until they're closed; if the guard can't be reached, the user may
    /// uninstall anyway.
    /// </summary>
    public static int FreeAll()
    {
        while (true)
        {
            System.IO.Pipes.NamedPipeClientStream pipe;
            try { pipe = P.Connect(); }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                Log.Error("Magic dungeons' guard, at uninstall", ex);
                return Confirm(Loc.Get("DungeonFreeAllNoGuard"), Loc.Get("DungeonUninstallAnyway")) ? 0 : 1;
            }
            string? why;
            using (pipe)
            {
                var locked = Locked();
                P.Write(pipe, P.FreeAll);
                switch (P.Read(pipe))
                {
                    case (P.Ok, _):
                        return 0;
                    case (P.Busy, var open):
                        why = string.Format(Loc.Get("DungeonFreeAllBusy"), Names(open));
                        break;
                    case (P.Ask, _):
                        (var done, why) = Converse(pipe, Loc.Get("DungeonFreeAllTitle"), null, null,
                            detail: string.Format(Loc.Get("DungeonFreeAllText"), Names(locked)),
                            label: Loc.Get("DungeonMasterOrCode"), wrong: Loc.Get("DungeonWrongMasterOrCode"), act: Loc.Get("DungeonFreeAllAct"));
                        if (done) return 0;
                        if (why is null) return Kept(); // given up
                        break;
                    case (P.No, [var reason]):
                        why = reason;
                        break;
                    default:
                        why = Loc.Get("DungeonNoGuard");
                        break;
                }
            }
            if (!Confirm(why, Loc.Get("DungeonTryAgain"))) return Kept();
        }
    }

    /// <summary>What's locked now, by its paths (asked apart, as the request that sets them free doesn't say).</summary>
    private static string[] Locked()
    {
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.List);
            return P.Read(pipe) is (P.Ok, var fields) ? [.. fields.Where((_, i) => i % 2 == 0)] : [];
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }

    /// <summary>Programs by their names, as they're known: "Notepad++, Steam".</summary>
    private static string Names(IEnumerable<string> paths) => string.Join(", ", paths.Select(Path.GetFileNameWithoutExtension));

    /// <summary>The uninstall stopped: Windows Installer says why (the installer's own text for a step that failed).</summary>
    private static int Kept() => 1;

    /// <summary>Something to say, and a button to go on (true) or Cancel.</summary>
    private static bool Confirm(string text, string act)
    {
        var asked = new DungeonPrompt(Loc.Get("DungeonFreeAllTitle"), text, null, "");
        asked._ok.Content = act;
        asked._ok.Click += (_, _) => asked.DialogResult = true;
        return asked.ShowDialog() == true;
    }

    // ------------------------------------------------------------ a program hidden while Windows was locked

    /// <summary>
    /// A hidden program's prompt, shown now (not as a dialog: there may be several): the guard checks
    /// what's given, and <paramref name="shown"/> runs once it's right. Later only puts it away.
    /// </summary>
    internal static DungeonPrompt ForHidden(string program, Action shown)
    {
        var prompt = new DungeonPrompt(string.Format(Loc.Get("DungeonHidden"), Path.GetFileNameWithoutExtension(program)), program, program, Loc.Get("DungeonPassword")) { _keep = true };
        prompt._cancel.Content = Loc.Get("DungeonLater");
        prompt._cancel.Click += (_, _) => prompt.WindowState = WindowState.Minimized;
        prompt._submit = async line =>
        {
            prompt._ok.IsEnabled = false;
            var (answer, wait) = await Task.Run(() => CheckShown(program, line));
            prompt._ok.IsEnabled = true;
            switch (answer)
            {
                case P.Ok:
                    prompt.CloseForGood();
                    shown();
                    return;
                case P.Wrong:
                    prompt._box.Clear();
                    prompt.Say(Loc.Get("DungeonWrong"));
                    prompt.WaitFor(wait);
                    break;
                default:
                    prompt.Say(Loc.Get("DungeonNoGuard"));
                    break;
            }
            prompt.Activate();
            prompt._box.Focus();
        };
        prompt.ForKey(HelloSalt(), helloAtOnce: true);
        prompt.Show();
        return prompt;
    }

    /// <summary>Closed: answered, or no longer needed.</summary>
    internal void CloseForGood()
    {
        _keep = false;
        Close();
    }

    /// <summary>The guard's word on a secret for a hidden program: ok, or wrong with the wait, or no.</summary>
    private static (string Answer, int Wait) CheckShown(string program, string line)
    {
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.Show, program);
            if (P.Read(pipe) is not (P.Ask, _) || P.Parse(line) is not var (verb, fields)) return (P.No, 0);
            P.Write(pipe, verb, fields);
            return P.Read(pipe) switch
            {
                (P.Ok, _) => (P.Ok, 0),
                (P.Wrong, [var wait]) => (P.Wrong, int.TryParse(wait, out var s) ? s : 0),
                _ => (P.No, 0),
            };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return (P.No, 0);
        }
    }

    // ------------------------------------------------------------ allowing this account's Windows Hello

    /// <summary>
    /// <c>--dungeon-hello</c>: asks for the master password, makes this account's Hello key (Windows asks
    /// the user), and has the guard allow what it signs. 0 when allowed.
    /// </summary>
    public static int Approve()
    {
        if (!HelloKey.IsSupported())
        {
            Tell(Loc.Get("DungeonNoHello"));
            return 1;
        }
        var prompt = new DungeonPrompt(Loc.Get("DungeonApproveTitle"), Loc.Get("DungeonApproveText"), null, Loc.Get("DungeonMaster"));
        prompt._ok.Content = Loc.Get("DungeonAllow");
        var allowed = false;
        prompt._ok.Click += async (_, _) =>
        {
            var master = prompt._box.Password;
            if (master.Length == 0) return;
            prompt._ok.IsEnabled = false;
            prompt.Say(Loc.Get("DungeonHelloAsking"));
            var (answer, wait) = await Task.Run(() => AllowHello(master));
            prompt._ok.IsEnabled = true;
            switch (answer)
            {
                case P.Ok:
                    allowed = true;
                    prompt.DialogResult = true;
                    return;
                case P.Wrong:
                    prompt._box.Clear();
                    prompt.Say(Loc.Get("DungeonWrongMaster") + (wait > 0 ? " " + WaitText(wait) : ""));
                    break;
                case null:
                    prompt.Say(null); // given up at Windows' own question
                    break;
                default:
                    prompt.Say(answer);
                    break;
            }
            prompt.Activate();
            prompt._box.Focus();
        };
        prompt.ShowDialog();
        if (allowed) Tell(Loc.Get("DungeonApproved"));
        return allowed ? 0 : 1;
    }

    /// <summary>Something to say, and OK.</summary>
    private static void Tell(string text)
    {
        var told = new DungeonPrompt(Loc.Get("DungeonApproveTitle"), text, null, "");
        told._ok.Content = Loc.Get("HumaOK");
        told._cancel.Visibility = Visibility.Collapsed; // only something said: nothing to cancel
        told._ok.Click += (_, _) => told.DialogResult = true;
        told.ShowDialog();
    }

    /// <summary>The guard's answer (ok, wrong, or why not; null if the user gave up at Hello), and any wait.</summary>
    private static (string? Answer, int Wait) AllowHello(string master)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        var (outcome, signature) = HelloKey.Sign(salt, create: true);
        if (outcome == HelloKey.Outcome.Cancelled) return (null, 0);
        if (signature is null) return (Loc.Get("DungeonNoHello"), 0);
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.HelloAdd, master, Convert.ToBase64String(salt), Convert.ToBase64String(signature));
            return P.Read(pipe) switch
            {
                (P.Ok, _) => (P.Ok, 0),
                (P.Wrong, [var wait]) => (P.Wrong, int.TryParse(wait, out var s) ? s : 0),
                (P.No, [var why]) => (why, 0),
                _ => (Loc.Get("DungeonNoGuard"), 0),
            };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return (Loc.Get("DungeonNoGuard"), 0);
        }
    }
}
