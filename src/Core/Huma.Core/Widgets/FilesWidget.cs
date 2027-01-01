using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// A folder's newest files, or the files opened lately (Windows' Recent items), a click away: the
/// flyout lists them with their icons; on the desktop or in a garden the newest show on the face.
/// Read when shown, never watched, so it costs nothing in between.
/// </summary>
internal sealed class FilesWidget : Widget
{
    private const int Listed = 15;
    private readonly StackPanel? _list;

    public FilesWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        var glyph = FaceGlyph(settings.Folder is null ? "" : "", look.Size >= 64 ? 0.3 : 0.5);
        if (look.Size >= 64)
        {
            _list = new StackPanel { Margin = new Thickness(6, 4, 6, 4), MaxWidth = look.Size * 3 };
            var title = FaceText(bold: true);
            title.Text = Title(settings);
            title.HorizontalAlignment = HorizontalAlignment.Left;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, title } };
            title.Margin = new Thickness(6, 0, 0, 0);
            SetFace(new StackPanel { Children = { head, _list } });
        }
        else SetFace(glyph);
        ToolTip = Title(settings);
    }

    private static string Title(WidgetSettings s) =>
        s.Folder is { } folder ? (Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder) : Loc.Get("WidgetRecentFiles");

    private static string RecentFolder => Environment.GetFolderPath(Environment.SpecialFolder.Recent);

    /// <summary>
    /// The newest entries of <paramref name="folder"/> (Recent items when null), newest first, without
    /// hidden and system ones; empty if it can't be read.
    /// </summary>
    internal static List<FileSystemInfo> Newest(string? folder, int count)
    {
        try
        {
            var info = new DirectoryInfo(folder ?? RecentFolder);
            if (!info.Exists) return new List<FileSystemInfo>();
            return info.EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .Where(i => folder is not null || i.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(i => i.LastWriteTimeUtc)
                .Take(count)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new List<FileSystemInfo>();
        }
    }

    /// <summary>A name as Explorer shows it: a shortcut's without ".lnk".</summary>
    internal static string Shown(FileSystemInfo item) =>
        item.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || item.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(item.Name) : item.Name;

    private DateTime _shownAt;
    private bool _reading;

    /// <summary>
    /// The folder read away from the shell's thread (a big, slow or offline one would freeze the
    /// docks and the desktop), with each entry's icon number; <paramref name="then"/> on this thread after.
    /// </summary>
    private void Read(int count, Action<List<(FileSystemInfo Item, int Icon)>> then)
    {
        var folder = Settings.Folder;
        var ui = Dispatcher;
        Task.Run(() => Newest(folder, count).Select(i => (i, IconOf(i.FullName))).ToList())
            .ContinueWith(t => ui.InvokeAsync(() => then(t.Result)), TaskScheduler.Default);
    }

    private static int IconOf(string path)
    {
        try { return ShellInfo.Describe(path).IconIndex; }
        catch (Exception) { return -1; } // no icon: the space stays
    }

    protected override void Update()
    {
        // Looked at again every half minute while shown, not every second.
        if (_list is null || _reading || DateTime.UtcNow - _shownAt < TimeSpan.FromSeconds(30)) return;
        _shownAt = DateTime.UtcNow;
        _reading = true;
        Read(5, found =>
        {
            _reading = false;
            ShowOnFace(found.Select(f => f.Item));
        });
    }

    private void ShowOnFace(IEnumerable<FileSystemInfo> items)
    {
        if (_list is null) return;
        _list.Children.Clear();
        foreach (var item in items)
        {
            var line = FaceText();
            line.FontSize = Math.Round(FaceFont * 0.8);
            line.Text = Shown(item);
            line.HorizontalAlignment = HorizontalAlignment.Left;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Margin = new Thickness(0, 2, 0, 0);
            line.Cursor = Cursors.Hand;
            var path = item.FullName;
            line.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Run(() => Launch.Open(path));
            };
            _list.Children.Add(line);
        }
    }

    protected override Action? Program => () => Open(Settings.Folder ?? RecentFolder);

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Entry(Loc.Get("WidgetFilesChoose"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("WidgetFilesChoose") };
            if (Settings.Folder is { } now && Directory.Exists(now)) dialog.InitialDirectory = now;
            if (dialog.ShowDialog() != true) return;
            Settings.Folder = dialog.FolderName;
            Changed();
        }));
        if (Settings.Folder is not null)
            menu.Items.Add(Entry(Loc.Get("WidgetRecentFiles"), () =>
            {
                Settings.Folder = null;
                Changed();
            }));
    }

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 320 };
        panel.Children.Add(Line(Title(Settings), 0.7));
        var rows = new StackPanel();
        panel.Children.Add(rows);
        var folder = Settings.Folder ?? RecentFolder;
        panel.Children.Add(Link(Loc.Get("WidgetOpenFolder"), () => Launch.Open(folder)));
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Read(Listed, found => Fill(rows, found, scale));
        return panel;
    }

    private void Fill(StackPanel rows, List<(FileSystemInfo Item, int Icon)> found, double scale)
    {
        if (found.Count == 0) rows.Children.Add(Line(Loc.Get(Settings.Folder is null ? "WidgetNoRecent" : "WidgetFolderEmpty"), 0.6));
        foreach (var (item, index) in found)
        {
            var path = item.FullName;
            var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            if (index >= 0)
                try { icon.Source = ShellInfo.Icon(index, 20, scale); }
                catch (Exception) { /* no icon: the space stays */ }
            var name = new TextBlock { Text = Shown(item), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = Rounded(new Border
            {
                Padding = new Thickness(6, 4, 6, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new DockPanel { Children = { icon, name } }, ToolTip = path,
            });
            row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                WidgetFlyout.CloseNow();
                Run(() => Launch.Open(path));
            };
            rows.Children.Add(row);
        }
    }
}
