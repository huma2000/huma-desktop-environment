using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Docks.Models;

namespace Docks.Views;

/// <summary>
/// A folder on a dock, opened next to it: a stack (a list, newest first) or a grid of icons, where
/// subfolders open in place. Made when opened and let go when closed, so a dock full of folders
/// costs nothing until one is opened. Clicking anywhere else closes it.
/// </summary>
internal static class FolderPopup
{
    /// <summary>The most a stack or grid shows; the rest is a click away in File Explorer.</summary>
    internal const int MaxShown = 60;

    public static void Open(FrameworkElement anchor, string folder, DockFolderView view, DockEdge edge, double dpiScale)
    {
        var popup = new Popup
        {
            PlacementTarget = anchor, StaysOpen = false, AllowsTransparency = true,
            Placement = edge switch
            {
                DockEdge.Bottom => PlacementMode.Top,
                DockEdge.Top => PlacementMode.Bottom,
                DockEdge.Left => PlacementMode.Right,
                _ => PlacementMode.Left,
            },
        };
        var frame = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8), BorderThickness = new Thickness(1), Margin = new Thickness(6),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        popup.Child = frame;

        void Show(string path)
        {
            var content = new StackPanel();
            var heading = new TextBlock { Text = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 4, 6) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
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
        popup.Closed += (_, _) => popup.Child = null; // let the icons go
        popup.IsOpen = true;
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
        ImageSource? image = null;
        try { image = ShellInfo.Icon(ShellInfo.Describe(path).IconIndex, size, scale); }
        catch (Exception) { /* no icon: the space stays */ }
        return new Image { Source = image, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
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
        var view = new Border { Child = content, Padding = new Thickness(4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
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
