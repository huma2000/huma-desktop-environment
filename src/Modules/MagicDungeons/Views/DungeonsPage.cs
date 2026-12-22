using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MagicDungeons.Services;
using P = Huma.Core.DungeonProtocol;

namespace MagicDungeons.Views;

/// <summary>
/// Magic dungeons' page, as things stand: turning it on for the PC (the administrator helper makes
/// the guard a service), the passwords and the recovery code, what's locked, this account's Windows
/// Hello, changing the everyday password, and turning it off again. Everything is the guard's:
/// this page only asks it.
/// </summary>
internal sealed class DungeonsPage : ScrollViewer
{
    public const string PageId = "magicdungeons";

    /// <summary>What the page was last built from.</summary>
    internal sealed record Facts(bool Installed, GuardStatus? Status, IReadOnlyList<(string Program, string State)> Locked, bool HelloThere);

    private readonly IDungeonGuard _guard;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };
    private bool _busy;

    public DungeonsPage(IDungeonGuard guard, bool refresh = true)
    {
        _guard = guard;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        if (!refresh) return;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _ = RefreshAsync(); };
        _ = RefreshAsync();
    }

    /// <summary>What the guard says now (off the UI thread), then the page built from it.</summary>
    internal async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try { Build(await Task.Run(() => Gather(_guard))); }
        finally { _busy = false; }
    }

    internal static Facts Gather(IDungeonGuard guard)
    {
        if (!guard.Installed) return new Facts(false, null, [], false);
        var status = guard.Status();
        var locked = status is { Vault: true } ? guard.List() ?? [] : [];
        var helloThere = status is { Vault: true, Hello: false } && HelloKey.IsSupported();
        return new Facts(true, status, locked, helloThere);
    }

    private TextBlock Heading(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Heading") };
    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint") };
    private static TextBlock Said() => new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };

    private static void Say(TextBlock said, string? text, bool problem = true)
    {
        said.Text = text ?? "";
        said.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem) said.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Error");
        else said.ClearValue(TextBlock.ForegroundProperty);
    }

    private static Button Action(string key) => new() { Content = Loc.Get(key), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(10, 3, 10, 3) };

    private PasswordBox Password(string labelKey)
    {
        var box = new PasswordBox { MinWidth = 260, Padding = new Thickness(4) };
        box.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        box.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "Huma.MenuForeground");
        box.SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.Get(labelKey));
        return box;
    }

    private DockPanel Row(string labelKey, UIElement field)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label"), Width = 240, TextWrapping = TextWrapping.Wrap }); // the fields one under another
        row.Children.Add(field);
        return row;
    }

    internal void Build(Facts facts)
    {
        _panel.Children.Clear();
        _panel.Children.Add(Hint(Loc.Get("DungeonsIntro")));
        if (!facts.Installed)
        {
            AddTurnOn();
            return;
        }
        if (facts.Status is not { } status)
        {
            _panel.Children.Add(Heading("DungeonsPcHeading"));
            _panel.Children.Add(Hint(Loc.Get("DungeonNoGuard")));
            return;
        }
        if (!status.Vault)
        {
            AddSetup();
            return;
        }
        AddLocked(facts.Locked);
        AddHello(status.Hello, facts.HelloThere);
        AddChange(status.Hello);
        AddTurnOff(facts.Locked.Count);
    }

    // ------------------------------------------------------------ on and off for the PC

    private void AddTurnOn()
    {
        _panel.Children.Add(Heading("DungeonsPcHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsNotOn")));
        var turnOn = Action("DungeonsTurnOn");
        var said = Said();
        turnOn.Click += async (_, _) => await AsAdministratorAsync(AdminProtocol.DungeonsOn, turnOn, said);
        _panel.Children.Add(turnOn);
        _panel.Children.Add(said);
    }

    private void AddTurnOff(int locked)
    {
        _panel.Children.Add(Heading("DungeonsOffHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsOffHint")));
        var turnOff = Action("DungeonsTurnOff");
        var said = Said();
        turnOff.Click += async (_, _) =>
        {
            if (locked > 0) Say(said, Loc.Get("DungeonsStillLocked"));
            else await AsAdministratorAsync(AdminProtocol.DungeonsOff, turnOff, said);
        };
        _panel.Children.Add(turnOff);
        _panel.Children.Add(said);
    }

    private async Task AsAdministratorAsync(string job, Button button, TextBlock said)
    {
        button.IsEnabled = false;
        Say(said, null);
        try
        {
            var code = await _guard.AsAdministratorAsync(job);
            if (code == AdminProtocol.Done)
            {
                await RefreshAsync();
                return;
            }
            Say(said, code == AdminProtocol.Refused ? Loc.Get("DungeonsStillLocked") : Loc.Format("DungeonsFailed", code));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Say(said, Loc.Get("DungeonsNoPermission"));
        }
        catch (Exception ex)
        {
            Log.Error($"Magic dungeons' {job} failed", ex);
            Say(said, Loc.Format("DungeonsFailed", ex.Message));
        }
        button.IsEnabled = true;
    }

    // ------------------------------------------------------------ the passwords, the first time

    /// <summary>What's wrong with the passwords typed to set it up (a string's key); null if nothing.</summary>
    internal static string? SetupProblem(string everyday, string everydayAgain, string master, string masterAgain)
    {
        if (everyday.Length == 0 || master.Length == 0) return "DungeonsEmpty";
        if (everyday != everydayAgain || master != masterAgain) return "DungeonsMismatch";
        if (!P.LongEnough(everyday) || !P.LongEnough(master)) return "DungeonsShort";
        if (everyday == master) return "DungeonsSame";
        return null;
    }

    private void AddSetup()
    {
        _panel.Children.Add(Heading("DungeonsSetupHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsSetupHint")));
        var (everyday, everydayAgain, master, masterAgain) = (Password("DungeonsEveryday"), Password("DungeonsAgain"), Password("DungeonsMaster"), Password("DungeonsAgain"));
        _panel.Children.Add(Row("DungeonsEveryday", everyday));
        _panel.Children.Add(Row("DungeonsAgain", everydayAgain));
        _panel.Children.Add(Row("DungeonsMaster", master));
        _panel.Children.Add(Row("DungeonsAgain", masterAgain));
        var setUp = Action("DungeonsSetUp");
        var said = Said();
        setUp.Click += async (_, _) =>
        {
            if (SetupProblem(everyday.Password, everydayAgain.Password, master.Password, masterAgain.Password) is { } problem)
            {
                Say(said, Loc.Format(problem, P.ShortestPassword));
                return;
            }
            setUp.IsEnabled = false;
            var (e, m) = (everyday.Password, master.Password);
            var (code, why) = await Task.Run(() => _guard.Setup(e, m));
            setUp.IsEnabled = true;
            if (code is null)
            {
                Say(said, why);
                return;
            }
            ShowRecovery(code);
        };
        _panel.Children.Add(setUp);
        _panel.Children.Add(said);
    }

    /// <summary>The recovery code, shown once: until it's kept, nothing else is on the page.</summary>
    internal void ShowRecovery(string code)
    {
        _panel.Children.Clear();
        _panel.Children.Add(Heading("DungeonsRecoveryHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsRecoveryText")));
        var shown = new TextBox { Text = code, IsReadOnly = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 16, Padding = new Thickness(6), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        shown.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        shown.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        System.Windows.Automation.AutomationProperties.SetName(shown, Loc.Get("DungeonsRecoveryHeading"));
        _panel.Children.Add(shown);
        var copy = Action("DungeonsCopy");
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(code); }
            catch (System.Runtime.InteropServices.ExternalException ex) { Log.Error("Copying the recovery code failed", ex); }
        };
        var kept = Action("DungeonsKept");
        kept.Click += async (_, _) => await RefreshAsync();
        _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { copy, kept } });
    }

    // ------------------------------------------------------------ what's locked

    private void AddLocked(IReadOnlyList<(string Program, string State)> locked)
    {
        _panel.Children.Add(Heading("DungeonsLockedHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsLockedHint")));
        var said = Said();
        if (locked.Count == 0) _panel.Children.Add(new TextBlock { Text = Loc.Get("DungeonsNoneLocked"), Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0) });
        foreach (var (program, state) in locked.OrderBy(l => Path.GetFileName(l.Program), StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            var free = new Button { Content = Loc.Get("DungeonsFree"), Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(free, Dock.Right);
            free.Click += async (_, _) => await ChangeAsync(P.Free, program, "DungeonsFreeTitle", said);
            row.Children.Add(free);
            var words = new StackPanel();
            var name = Path.GetFileNameWithoutExtension(program);
            var note = state switch { "Open" => Loc.Get("DungeonsOpenNow"), "Missing" or "Updated" => Loc.Get("DungeonsFixing"), _ => null };
            words.Children.Add(new TextBlock { Text = note is null ? name : $"{name} · {note}", FontWeight = FontWeights.SemiBold });
            words.Children.Add(new TextBlock { Text = program, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(words);
            System.Windows.Automation.AutomationProperties.SetName(free, Loc.Format("DungeonsFreeTitle", name));
            _panel.Children.Add(row);
        }
        var add = Action("DungeonsLock");
        add.Click += async (_, _) =>
        {
            var choose = new Microsoft.Win32.OpenFileDialog { Title = Loc.Get("DungeonsChoose"), Filter = Loc.Get("DungeonsPrograms") + " (*.exe)|*.exe", CheckFileExists = true };
            if (choose.ShowDialog(Window.GetWindow(this)) == true) await ChangeAsync(P.Lock, choose.FileName, "DungeonsLockTitle", said);
        };
        _panel.Children.Add(add);
        _panel.Children.Add(said);
    }

    /// <summary>Locking or setting free: the guard asks for the password in HDE's prompt.</summary>
    private async Task ChangeAsync(string verb, string program, string titleKey, TextBlock said)
    {
        Say(said, null);
        var (pipe, why) = await Task.Run(() => _guard.Begin(verb, program));
        if (pipe is null)
        {
            Say(said, why);
            return;
        }
        using (pipe)
        {
            var (done, refused) = DungeonPrompt.Converse(pipe, Loc.Format(titleKey, Path.GetFileNameWithoutExtension(program)), program, Window.GetWindow(this));
            if (!done)
            {
                Say(said, refused);
                return;
            }
        }
        await RefreshAsync();
    }

    // ------------------------------------------------------------ Windows Hello

    private void AddHello(bool allowed, bool there)
    {
        _panel.Children.Add(Heading("DungeonsHelloHeading"));
        if (allowed)
        {
            _panel.Children.Add(Hint(Loc.Get("DungeonsHelloOn")));
            var stop = Action("DungeonsHelloStop");
            stop.Click += async (_, _) =>
            {
                stop.IsEnabled = false;
                await Task.Run(() =>
                {
                    _guard.RemoveHello();
                    HelloKey.Delete();
                });
                await RefreshAsync();
            };
            _panel.Children.Add(stop);
            return;
        }
        if (!there)
        {
            _panel.Children.Add(Hint(Loc.Get("DungeonsHelloMissing")));
            return;
        }
        _panel.Children.Add(Hint(Loc.Get("DungeonsHelloOff")));
        var use = Action("DungeonsHelloUse");
        use.Click += async (_, _) =>
        {
            if (DungeonPrompt.Approve() == 0) await RefreshAsync();
        };
        _panel.Children.Add(use);
    }

    // ------------------------------------------------------------ a new everyday password

    private void AddChange(bool hello)
    {
        _panel.Children.Add(Heading("DungeonsChangeHeading"));
        _panel.Children.Add(Hint(Loc.Get("DungeonsChangeHint")));
        var (master, everyday, again) = (Password("DungeonsMasterOrCode"), Password("DungeonsNewEveryday"), Password("DungeonsAgain"));
        var masterRow = Row("DungeonsMasterOrCode", master);
        _panel.Children.Add(masterRow);
        _panel.Children.Add(Row("DungeonsNewEveryday", everyday));
        _panel.Children.Add(Row("DungeonsAgain", again));
        var said = Said();
        var change = Action("DungeonsChange");
        var withHello = Action("DungeonsChangeWithHello");
        withHello.Visibility = hello ? Visibility.Visible : Visibility.Collapsed;

        string? NewOne()
        {
            if (everyday.Password.Length == 0 || everyday.Password != again.Password)
            {
                Say(said, Loc.Get(everyday.Password.Length == 0 ? "DungeonsEmpty" : "DungeonsMismatch"));
                return null;
            }
            if (!P.LongEnough(everyday.Password))
            {
                Say(said, Loc.Format("DungeonsShort", P.ShortestPassword));
                return null;
            }
            return everyday.Password;
        }
        async Task SendAsync(Func<Answer> send)
        {
            change.IsEnabled = withHello.IsEnabled = false;
            var answer = await Task.Run(send);
            change.IsEnabled = withHello.IsEnabled = true;
            if (answer.Ok)
            {
                master.Clear();
                everyday.Clear();
                again.Clear();
                Say(said, Loc.Get("DungeonsChanged"), problem: false);
                return;
            }
            Say(said, answer.Verb == P.Wrong
                ? Loc.Get("DungeonsWrongMaster") + (answer.Wait > 0 ? " " + DungeonPrompt.WaitText(answer.Wait) : "")
                : answer.Why);
        }

        change.Click += async (_, _) =>
        {
            if (NewOne() is not { } newOne) return;
            if (master.Password.Length == 0)
            {
                Say(said, Loc.Get("DungeonsEmpty"));
                return;
            }
            var secret = master.Password;
            await SendAsync(() => _guard.Reset(secret, newOne, byHello: false));
        };
        withHello.Click += async (_, _) =>
        {
            if (NewOne() is not { } newOne) return;
            Say(said, Loc.Get("DungeonHelloAsking"), problem: false);
            await SendAsync(() =>
            {
                if (_guard.HelloSalt() is not { } salt) return new Answer(P.No, Why: Loc.Get("DungeonNoHello"));
                var (outcome, signature) = HelloKey.Sign(salt);
                return signature is null
                    ? new Answer(P.No, Why: outcome == HelloKey.Outcome.Cancelled ? null : Loc.Get("DungeonHelloFailed"))
                    : _guard.Reset(Convert.ToBase64String(signature), newOne, byHello: true);
            });
        };
        _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { change, withHello } });
        _panel.Children.Add(said);
    }
}
