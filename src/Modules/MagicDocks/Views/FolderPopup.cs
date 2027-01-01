using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MagicDocks.Models;

namespace MagicDocks.Views;

/// <summary>
/// A folder on a dock, opened next to it: a stack (a list, newest first) or a grid of icons, where
/// subfolders open in place. Made when opened and let go when closed, so a dock full of folders
/// costs nothing until one is opened. Clicking anywhere else closes it.
/// </summary>
internal static class FolderPopup
{
    /// <summary>The most a stack or grid shows; the rest is a click away in File Explorer.</summary>
    internal const int MaxShown = 60;

    /// <summary>The folder item whose popup a press outside just closed (a click on it closes, not reopens).</summary>
    private static (FrameworkElement? Anchor, DateTime At) _closedBy;

    /// <summary>Opens the folder by its item; null if this click only closed its open popup.</summary>
    public static Popup? Open(FrameworkElement anchor, string folder, DockFolderView view, DockEdge edge, double dpiScale, double growth = 0)
    {
        if (_closedBy.Anchor == anchor && DateTime.UtcNow - _closedBy.At < TimeSpan.FromSeconds(1))
        {
            _closedBy = default;
            return null;
        }
        // Docks never take the focus, so Windows doesn't let the popup hold the mouse, and WPF's own
        // "closes when clicking elsewhere" never hears of the click: a press outside it is watched for.
        var popup = new Popup
        {
            PlacementTarget = anchor, StaysOpen = true, AllowsTransparency = true,
            Placement = edge switch
            {
                DockEdge.Bottom => PlacementMode.Top,
                DockEdge.Top => PlacementMode.Bottom,
                DockEdge.Left => PlacementMode.Right,
                _ => PlacementMode.Left,
            },
            // Clear of the item's icon, grown under the pointer.
            HorizontalOffset = edge switch { DockEdge.Left => growth, DockEdge.Right => -growth, _ => 0 },
            VerticalOffset = edge switch { DockEdge.Top => growth, DockEdge.Bottom => -growth, _ => 0 },
        };
        var frame = new Border
        {
            CornerRadius = new CornerRadius(Theme.Corners.Menu + 4), Padding = new Thickness(8), BorderThickness = new Thickness(1), Margin = new Thickness(6),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        popup.Child = frame;

        void Show(string path)
        {
            var content = new StackPanel();
            var title = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;
            var inside = !string.Equals(path.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            // In a subfolder (a grid opens them in place): the heading goes back up a level.
            var heading = new TextBlock { Text = inside ? "←  " + title : title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 4, 6) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
            if (inside && Path.GetDirectoryName(path.TrimEnd('\\')) is { } parent)
            {
                heading.Cursor = System.Windows.Input.Cursors.Hand;
                heading.ToolTip = Loc.Get("DockFolderBack");
                heading.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    Show(parent);
                };
            }
            content.Children.Add(heading);

            var (entries, more) = List(path, view);
            if (entries is null) content.Children.Add(Note(Loc.Get("DockFolderMissing")));
            else if (entries.Count == 0) content.Children.Add(Note(Loc.Get("DockFolderEmpty")));
            else
            {
                Panel items = view == DockFolderView.Grid ? new WrapPanel { MaxWidth = 5 * 92 } : new StackPanel();
                foreach (var entry in entries)
                {
                    var isFolder = Directory.Exists(entry);
                    var element = view == DockFolderView.Grid ? GridEntry(entry, dpiScale) : StackEntry(entry, dpiScale);
                    element.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        if (isFolder && view == DockFolderView.Grid) Show(entry); // in place
                        else
                        {
                            popup.IsOpen = false;
                            try { Launch.Open(entry); }
                            catch (Exception ex) { Log.Error($"Opening {entry} from a dock failed", ex); }
                        }
                    };
                    items.Children.Add(element);
                }
                content.Children.Add(new ScrollViewer
                {
                    Content = items, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                });
                if (more > 0) content.Children.Add(Note(Loc.Format("DockFolderMore", more)));
            }

            var explorer = new TextBlock { Text = Loc.Get("DockOpenInExplorer"), Margin = new Thickness(4, 8, 4, 0), Cursor = System.Windows.Input.Cursors.Hand, TextDecorations = TextDecorations.Underline };
            explorer.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
            explorer.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                popup.IsOpen = false;
                Launch.Explorer($"\"{path}\"");
            };
            content.Children.Add(explorer);
            frame.Child = content;
        }

        Show(folder);
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        watch.Tick += (_, _) =>
        {
            if (!PressedOutside(frame)) return;
            if (anchor.IsMouseOver) _closedBy = (anchor, DateTime.UtcNow);
            popup.IsOpen = false;
        };
        popup.Opened += (_, _) => watch.Start();
        popup.Closed += (_, _) =>
        {
            watch.Stop();
            popup.Child = null; // let the icons go
        };
        popup.IsOpen = true;
        return popup;
    }

    /// <summary>A mouse button is down with the pointer outside the popup.</summary>
    private static bool PressedOutside(FrameworkElement content)
    {
        if (!NativeMethods.IsKeyDown(0x01) && !NativeMethods.IsKeyDown(0x02) && !NativeMethods.IsKeyDown(0x04)) return false;
        if (PresentationSource.FromVisual(content) is not System.Windows.Interop.HwndSource source
            || !NativeMethods.GetWindowRect(source.Handle, out var r) || !NativeMethods.GetCursorPos(out var p)) return true;
        return p.X < r.Left || p.X >= r.Right || p.Y < r.Top || p.Y >= r.Bottom;
    }

    /// <summary>
    /// What a folder shows: folders first, then files; a stack newest first, a grid by name. Hidden
    /// and system items are left out, as File Explorer does by default. Null if the folder is gone.
    /// </summary>
    internal static (List<string>? Entries, int More) List(string folder, DockFolderView view)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists) return (null, 0);
            var all = info.EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .ToList();
            var ordered = view == DockFolderView.Stack
                ? all.OrderByDescending(i => i.LastWriteTimeUtc)
                : all.OrderBy(i => i is FileInfo).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase);
            var shown = ordered.Take(MaxShown).Select(i => i.FullName).ToList();
            return (shown, all.Count - shown.Count);
        }
        catch (Exception ex)
        {
            Log.Error($"Listing {folder} for a dock failed", ex);
            return (null, 0);
        }
    }

    private static FrameworkElement StackEntry(string path, double scale)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Icon(path, 24, scale));
        row.Children.Add(Label(path, TextAlignment.Left, 260, new Thickness(8, 0, 4, 0)));
        return Hover(row);
    }

    private static FrameworkElement GridEntry(string path, double scale)
    {
        var cell = new StackPanel { Width = 84 };
        var icon = Icon(path, 48, scale);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        cell.Children.Add(icon);
        var label = Label(path, TextAlignment.Center, 84, new Thickness(0, 4, 0, 0));
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 34;
        cell.Children.Add(label);
        return Hover(cell);
    }

    private static FrameworkElement Icon(string path, int size, double scale)
    {
        var view = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        void Show(int index)
        {
            try { view.Source = ShellInfo.Icon(index, size, scale); }
            catch (Exception) { /* no icon: the space stays */ }
        }
        try
        {
            // A folder on another computer: its icons come when they're known, not holding up the shell.
            if (ShellInfo.IconIndexSoon(path, () => view.Dispatcher.InvokeAsync(() => { if (ShellInfo.IconIndexSoon(path, () => { }) is { } later) Show(later); })) is { } index)
                Show(index);
        }
        catch (Exception) { /* no icon: the space stays */ }
        return view;
    }

    private static TextBlock Label(string path, TextAlignment align, double width, Thickness margin)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name); // as File Explorer shows shortcuts
        var text = new TextBlock
        {
            Text = name, TextAlignment = align, MaxWidth = width, Margin = margin, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = path,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        return text;
    }

    private static FrameworkElement Hover(FrameworkElement content)
    {
        var view = new Border { Child = content, Padding = new Thickness(4), CornerRadius = new CornerRadius(Theme.Corners.Small + 2), Background = Brushes.Transparent };
        view.MouseEnter += (_, _) => view.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        view.MouseLeave += (_, _) => view.Background = Brushes.Transparent;
        return view;
    }

    private static TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, Margin = new Thickness(4, 2, 4, 2), Opacity = 0.75 };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        return note;
    }
}
