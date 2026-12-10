using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Huma.Core;

/// <summary>
/// Makes or changes an action (<see cref="HumaAction"/>): open an item, run a program, press keys,
/// or a module's command. Shared by every module that lets the user choose what a click does
/// (dock items, menu slices). Its text is in HUMA's own table ("HumaAction…").
/// </summary>
public sealed class ActionEditor : Window
{
    private readonly ComboBox _kind = new() { MinWidth = 320 };
    private readonly TextBox _target = new() { MinWidth = 320 };
    private readonly TextBox _arguments = new() { MinWidth = 320 };
    private readonly TextBox _folder = new() { MinWidth = 320 };
    private readonly TextBox _keys = new() { MinWidth = 220 };
    private readonly ComboBox _command = new() { MinWidth = 320 };
    private readonly TextBox _title = new() { MinWidth = 320 };
    private readonly TextBlock _problem = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _targetRow, _argumentsRow, _folderRow, _keysRow, _commandRow;
    private readonly Button _record;
    private bool _recording;

    private ActionEditor(HumaAction? action)
    {
        Title = Loc.Get("HumaActionEditorTitle");
        Width = 720;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        foreach (var (kind, key) in new[]
        {
            (HumaActionKind.Open, "HumaActionOpen"), (HumaActionKind.Run, "HumaActionRun"),
            (HumaActionKind.Keys, "HumaActionKeys"), (HumaActionKind.Command, "HumaActionCommand"),
        })
            _kind.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = kind });
        foreach (var (id, title) in HumaActions.Commands)
            _command.Items.Add(new ComboBoxItem { Content = title, Tag = id });

        var browse = new Button { Content = Loc.Get("HumaActionBrowse"), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) => BrowseFile(_target);
        var browseFolder = new Button { Content = Loc.Get("HumaActionBrowseFolder"), Margin = new Thickness(6, 0, 0, 0) };
        browseFolder.Click += (_, _) => BrowseFolder(_target);
        var startsIn = new Button { Content = Loc.Get("HumaActionBrowseFolder"), Margin = new Thickness(6, 0, 0, 0) };
        startsIn.Click += (_, _) => BrowseFolder(_folder);
        _record = new Button { Content = Loc.Get("HumaActionRecord"), Margin = new Thickness(6, 0, 0, 0) };
        _record.Click += (_, _) => Record(!_recording);
        PreviewKeyDown += OnPreviewKeyDown;

        var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        panel.Children.Add(Row("HumaActionKind", _kind));
        panel.Children.Add(_targetRow = Row("HumaActionTarget", _target, browse, browseFolder));
        panel.Children.Add(_argumentsRow = Row("HumaActionArguments", _arguments));
        panel.Children.Add(_folderRow = Row("HumaActionFolder", _folder, startsIn));
        panel.Children.Add(_keysRow = Row("HumaActionKeysLabel", _keys, _record));
        panel.Children.Add(_commandRow = Row("HumaActionCommandLabel", _command));
        panel.Children.Add(Row("HumaActionTitle", _title));
        _problem.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        panel.Children.Add(_problem);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = Loc.Get("HumaOK"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Loc.Get("HumaCancel"), MinWidth = 80, IsCancel = true });
        panel.Children.Add(buttons);
        Content = panel;

        Load(action ?? new HumaAction());
        _kind.SelectionChanged += (_, _) => ShowRows();
        _command.SelectionChanged += (_, _) => ShowRows();
        ShowRows();
        // Opened from a dock or a menu, HUMA isn't the program in front: the editor comes forward.
        Loaded += (_, _) =>
        {
            Activate();
            _kind.Focus();
        };
    }

    /// <summary>The result, once OK was pressed.</summary>
    private HumaAction? Result { get; set; }

    /// <summary>Opens the editor on <paramref name="action"/> (null: a new one). Null if cancelled.</summary>
    public static HumaAction? Edit(HumaAction? action = null)
    {
        var editor = new ActionEditor(action);
        return editor.ShowDialog() == true ? editor.Result : null;
    }

    private void Load(HumaAction action)
    {
        _kind.SelectedItem = _kind.Items.Cast<ComboBoxItem>().First(i => (HumaActionKind)i.Tag == action.Kind);
        switch (action.Kind)
        {
            case HumaActionKind.Keys: _keys.Text = action.Target; break;
            case HumaActionKind.Command:
                _command.SelectedItem = _command.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, action.Target, StringComparison.OrdinalIgnoreCase));
                if (_command.SelectedItem is null && action.Target.Length > 0)
                {
                    // A command whose module is off now: kept, so turning the module on again brings it back.
                    var kept = new ComboBoxItem { Content = action.Target, Tag = action.Target };
                    _command.Items.Add(kept);
                    _command.SelectedItem = kept;
                }
                break;
            default: _target.Text = action.Target; break;
        }
        _arguments.Text = action.Arguments ?? "";
        _folder.Text = action.WorkingFolder ?? "";
        _title.Text = action.Title ?? "";
    }

    private HumaActionKind Kind => (HumaActionKind)((ComboBoxItem)_kind.SelectedItem).Tag;

    private void ShowRows()
    {
        var kind = Kind;
        _targetRow.Visibility = kind is HumaActionKind.Open or HumaActionKind.Run ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)_targetRow.Children[0]).Text = Loc.Get(kind == HumaActionKind.Run ? "HumaActionProgram" : "HumaActionTarget");
        // A command's text (what to search for), for commands that take one.
        var text = kind == HumaActionKind.Command && (_command.SelectedItem as ComboBoxItem)?.Tag is string id && HumaActions.TakesText(id);
        _argumentsRow.Visibility = kind == HumaActionKind.Run || text ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)_argumentsRow.Children[0]).Text = Loc.Get(text ? "HumaActionCommandText" : "HumaActionArguments");
        _folderRow.Visibility = kind == HumaActionKind.Run ? Visibility.Visible : Visibility.Collapsed;
        _keysRow.Visibility = kind == HumaActionKind.Keys ? Visibility.Visible : Visibility.Collapsed;
        _commandRow.Visibility = kind == HumaActionKind.Command ? Visibility.Visible : Visibility.Collapsed;
        if (kind == HumaActionKind.Command && _command.Items.Count == 0) Problem("HumaActionNoCommands");
        else _problem.Visibility = Visibility.Collapsed;
    }

    private void Accept()
    {
        Record(false);
        var kind = Kind;
        var target = kind switch
        {
            HumaActionKind.Keys => _keys.Text.Trim(),
            HumaActionKind.Command => (_command.SelectedItem as ComboBoxItem)?.Tag as string ?? "",
            _ => _target.Text.Trim(),
        };
        if (target.Length == 0 || (kind == HumaActionKind.Keys && HumaActions.ParseKeys(target) is null))
        {
            Problem("HumaActionInvalid");
            return;
        }
        Result = new HumaAction
        {
            Kind = kind,
            Target = target,
            Arguments = (kind == HumaActionKind.Run || (kind == HumaActionKind.Command && HumaActions.TakesText(target))) && _arguments.Text.Trim() is { Length: > 0 } args ? args : null,
            WorkingFolder = kind == HumaActionKind.Run && _folder.Text.Trim() is { Length: > 0 } folder ? folder : null,
            Title = _title.Text.Trim() is { Length: > 0 } title ? title : null,
        };
        DialogResult = true;
    }

    private void Problem(string key)
    {
        _problem.Text = Loc.Get(key);
        _problem.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------ recording keys

    private void Record(bool on)
    {
        _recording = on;
        _record.Content = Loc.Get(on ? "HumaActionRecording" : "HumaActionRecord");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // wait for the key that goes with them
        e.Handled = true;
        if (KeyName(key) is not { } name) return;
        var parts = new List<string>();
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) parts.Add("Win");
        parts.Add(name);
        _keys.Text = string.Join("+", parts);
        Record(false);
    }

    /// <summary>A key's name as <see cref="HumaActions.ParseKeys"/> reads it; null for keys it doesn't know.</summary>
    internal static string? KeyName(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        >= Key.F1 and <= Key.F24 => "F" + (key - Key.F1 + 1),
        Key.Escape => "Esc", Key.Tab => "Tab", Key.Return => "Enter", Key.Space => "Space", Key.Back => "Backspace",
        Key.Delete => "Delete", Key.Insert => "Insert", Key.Home => "Home", Key.End => "End",
        Key.PageUp => "PageUp", Key.PageDown => "PageDown",
        Key.Left => "Left", Key.Up => "Up", Key.Right => "Right", Key.Down => "Down",
        Key.PrintScreen => "PrintScreen", Key.Apps => "Apps",
        Key.VolumeMute => "VolumeMute", Key.VolumeDown => "VolumeDown", Key.VolumeUp => "VolumeUp",
        Key.MediaNextTrack => "MediaNext", Key.MediaPreviousTrack => "MediaPrevious", Key.MediaStop => "MediaStop",
        Key.MediaPlayPause => "MediaPlayPause",
        _ => null,
    };

    // ------------------------------------------------------------ layout and pickers

    private StackPanel Row(string labelKey, FrameworkElement control, params FrameworkElement[] after)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        var label = new TextBlock { Text = Loc.Get(labelKey), TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(WidthProperty, "Huma.LabelWidthNarrow");
        row.Children.Add(label);
        row.Children.Add(control);
        foreach (var extra in after) row.Children.Add(extra);
        return row;
    }

    private void BrowseFile(TextBox into)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { DereferenceLinks = false };
        if (dialog.ShowDialog(this) == true) into.Text = dialog.FileName;
    }

    private void BrowseFolder(TextBox into)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) into.Text = dialog.FolderName;
    }
}
