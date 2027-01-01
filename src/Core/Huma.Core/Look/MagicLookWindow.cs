using Huma.Core.Native;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core;

/// <summary>
/// Magic look, HDE's preview of an item without opening it (set up in <see cref="MagicLook"/>). Pictures are drawn by WPF, video and
/// audio play in a media element, text files show their text, and everything else (PDF, Office…)
/// goes through the preview handlers installed in Windows. Anything else shows its thumbnail or
/// icon with its details. ← → (or ↑ ↓) go through the items it was opened on; Enter opens the
/// item; Esc or the magic look key closes it, and the window that had the keyboard gets it back.
/// </summary>
public sealed class MagicLookWindow : Window
{
    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif",
        ".avif", ".jxr", ".wdp", ".dds",
    };

    private static readonly HashSet<string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mpg", ".mpeg", ".3gp",
        ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus",
    };

    private static readonly HashSet<string> AudioTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus",
    };

    /// <summary>Text shown as text (the preview handlers for these, if any, add nothing).</summary>
    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".log", ".json", ".jsonc", ".xml", ".csv", ".tsv", ".ini", ".cfg", ".conf", ".config", ".yaml", ".yml",
        ".toml", ".cs", ".xaml", ".csproj", ".sln", ".js", ".mjs", ".ts", ".tsx", ".jsx", ".py", ".ps1", ".psm1", ".bat", ".cmd", ".sh",
        ".html", ".htm", ".xhtml", ".shtml", ".mht", ".mhtml", // as text: Windows' preview would fetch their pictures from the internet
        ".css", ".scss", ".sql", ".c", ".h", ".cpp", ".hpp", ".java", ".kt", ".go", ".rs", ".rb", ".php", ".lua", ".r", ".swift",
        ".gitignore", ".editorconfig", ".reg", ".srt", ".vtt", ".nfo", ".tex", ".bib",
    };

    /// <summary>Fonts WPF can draw from their file (Windows' font preview handler draws them as black bars when hosted).</summary>
    private static readonly HashSet<string> FontTypes = new(StringComparer.OrdinalIgnoreCase) { ".ttf", ".otf", ".ttc" };

    /// <summary>Most text read from a file (a huge log shows its beginning).</summary>
    private const int MaxTextChars = 256 * 1024;

    private static MagicLookWindow? _open;

    private readonly IReadOnlyList<string> _items;
    private int _index;
    private readonly IntPtr _keyboardFrom;
    private readonly Action? _closed;
    private readonly Action<string>? _opened;
    private readonly Grid _content = new();
    private readonly TextBlock _details = new() { Margin = new Thickness(12, 6, 12, 8), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.75 };
    private PreviewHandlerHost? _handler;
    private MediaElement? _media;
    private int _version;
    private string _name = "";

    /// <summary>The magic look window, if one is open (the keyboard hook closes it with Esc even when a preview has the keyboard).</summary>
    public static IntPtr OpenHandle { get; private set; }

    public static bool IsOpen => _open is not null;

    /// <summary>
    /// Previews <paramref name="items"/>[<paramref name="index"/>], on the screen at <paramref name="near"/>
    /// (a screen point). <paramref name="closed"/> runs when it closes (e.g. to give a search box its keyboard back);
    /// <paramref name="opened"/> with the item's path if it's opened from here (to count it).
    /// </summary>
    public static void Show(IReadOnlyList<string> items, int index, POINT near, Action? closed = null, Action<string>? opened = null)
    {
        if (items.Count == 0) return;
        index = Math.Clamp(index, 0, items.Count - 1);
        // PowerToys Peek, when that's the choice; this window for what Peek can't show (the Recycle Bin…).
        if (MagicLook.Settings.With == MagicLookWith.PowerToysPeek && _open is null && PowerToys.TryPeek(items, index, closed))
            return;
        if (_open is not null)
        {
            // Already open: the same item closes it (Space twice), another one is shown in it.
            var same = ReferenceEquals(_open._items, items) ? _open._index == index : _open.Current.Equals(items[index], StringComparison.OrdinalIgnoreCase);
            _open.Close();
            if (same) return;
        }
        _open = new MagicLookWindow(items, index, near, closed, opened);
        _open.Show();
        _open.Activate();
    }

    public static void CloseOpen() => _open?.Close();

    private MagicLookWindow(IReadOnlyList<string> items, int index, POINT near, Action? closed, Action<string>? opened)
    {
        _items = items;
        _index = index;
        _closed = closed;
        _opened = opened;
        _keyboardFrom = GetForegroundWindow();

        Topmost = true;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");

        var root = new DockPanel();
        DockPanel.SetDock(_details, Dock.Bottom);
        _details.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        root.Children.Add(_details);
        root.Children.Add(_content);
        Content = root;

        // About two thirds of the screen the item is on, centered there.
        var monitor = DisplaySetup.Current().FromRect(new RECT { Left = near.X, Top = near.Y, Right = near.X + 1, Bottom = near.Y + 1 });
        var scale = Math.Max(1, monitor.Scale);
        Width = monitor.Work.Width * 0.62 / scale;
        Height = monitor.Work.Height * 0.72 / scale;
        Left = (monitor.Work.Left + monitor.Work.Width * 0.19) / scale;
        Top = (monitor.Work.Top + monitor.Work.Height * 0.14) / scale;
        SourceInitialized += (_, _) =>
        {
            // In physical pixels, on that monitor (WPF's Left/Top assume one DPI for every screen).
            var hwnd = new WindowInteropHelper(this).Handle;
            OpenHandle = hwnd;
            var w = (int)(monitor.Work.Width * 0.62);
            var h = (int)(monitor.Work.Height * 0.72);
            SetWindowPos(hwnd, IntPtr.Zero, monitor.Work.Left + (monitor.Work.Width - w) / 2, monitor.Work.Top + (monitor.Work.Height - h) / 2,
                w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        };

        PreviewKeyDown += OnKey;
        Loaded += (_, _) => ShowItem();
        Closed += (_, _) => OnClosed();
    }

    private string Current => _items[_index];

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Keys for a text box inside the preview (selecting, scrolling) stay there, except Esc.
        if (key == Key.Escape || (Gestures.Matches(MagicLook.Settings.Key, e) && e.OriginalSource is not TextBox))
            Close();
        else if (key is Key.Right or Key.Down && e.OriginalSource is not TextBox) Step(1);
        else if (key is Key.Left or Key.Up && e.OriginalSource is not TextBox) Step(-1);
        else if (key == Key.Enter) OpenItem();
        else return;
        e.Handled = true;
    }

    private void Step(int by)
    {
        if (_items.Count < 2) return;
        _index = (_index + by + _items.Count) % _items.Count;
        ShowItem();
    }

    private void OpenItem()
    {
        var path = Current;
        Close();
        _opened?.Invoke(path);
        try { Launch.Open(path.StartsWith("::", StringComparison.Ordinal) ? "shell:" + path : path); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("MagicLookCouldNotOpen", path, ex.Message), Loc.Get("MagicLookTitle")); }
    }

    // ------------------------------------------------------------ what's shown

    private void ShowItem()
    {
        var version = ++_version;
        ClearContent();
        var path = Current;
        var isShellItem = path.StartsWith("::", StringComparison.Ordinal);
        var (name, type, iconIndex) = ShellInfo.Describe(isShellItem ? "shell:" + path : path);
        _name = name;
        Title = _items.Count > 1 ? $"{name}  ({_index + 1}/{_items.Count})" : name;
        _details.Text = Details(path, type);

        var ext = Path.GetExtension(path);
        if (isShellItem || Directory.Exists(path) || !File.Exists(path)) ShowSummary(path, iconIndex, version);
        else if (PictureTypes.Contains(ext)) ShowPicture(path, iconIndex, version);
        else if (MediaTypes.Contains(ext) && !GoesOnline(path)) ShowMedia(path, iconIndex, version);
        else if (MediaTypes.Contains(ext)) ShowSummary(path, iconIndex, version);
        else if (TextTypes.Contains(ext)) ShowText(path, iconIndex, version);
        else if (FontTypes.Contains(ext) && ShowFont(path)) { /* shown */ }
        else if (PreviewHandlerHost.HasHandler(path))
        {
            // Another program's code reads the file just by looking at it: not one that came from the
            // internet, until the user opens or unblocks it (File Explorer's preview pane does the same).
            if (Downloaded.Is(path))
            {
                _details.Text = Loc.Get("MagicLookBlocked") + Environment.NewLine + _details.Text;
                ShowText(path, iconIndex, version, onlyIfText: true);
            }
            else ShowWithHandler(path, iconIndex, version);
        }
        else ShowText(path, iconIndex, version, onlyIfText: true);
    }

    /// <summary>Whether playing the file could go on the internet (<see cref="LocalFile.MediaGoesOnline(string)"/>); one that can't be read isn't played.</summary>
    private static bool GoesOnline(string path)
    {
        try { return LocalFile.MediaGoesOnline(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private void ClearContent()
    {
        _handler?.Close();
        _handler?.Dispose();
        _handler = null;
        if (_media is not null)
        {
            _media.Stop();
            _media.Close();
            _media = null;
        }
        _content.Children.Clear();
    }

    private static string Details(string path, string type)
    {
        var culture = Loc.Culture;
        try
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return $"{type}  ·  {FileNames.FormatSize(info.Length, culture)}  ·  {info.LastWriteTime.ToString("g", culture)}";
            }
            if (Directory.Exists(path))
            {
                var count = Directory.EnumerateFileSystemEntries(path).Take(10000).Count();
                return $"{type}  ·  {Loc.Format("MagicLookItems", count)}  ·  {Directory.GetLastWriteTime(path).ToString("g", culture)}";
            }
        }
        catch (Exception) { /* no access: just the type */ }
        return type;
    }

    private void ShowPicture(string path, int iconIndex, int version)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var maxPixels = (int)Math.Max(800, ActualWidth * scale * 1.5);
        Task.Run(() => LoadPicture(path, maxPixels)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (version != _version) return;
            if (t.IsFaulted || t.Result is not { PixelWidth: > 0 } picture) ShowSummary(path, iconIndex, version);
            else _content.Children.Add(Fit(new Image { Source = picture, Stretch = Stretch.Uniform }, picture.PixelWidth / scale, picture.PixelHeight / scale));
        }));
    }

    /// <summary>
    /// The picture, decoded no bigger than needed (never bigger than it is), turned the way the camera
    /// says it was held (EXIF orientation). Safe on any thread: the result is frozen.
    /// </summary>
    internal static BitmapSource LoadPicture(string path, int maxPixels)
    {
        var uri = new Uri(path);
        int width, height, rotation = 0;
        // Its size and how it was held, read from a file closed right after (a frame made from the
        // address would keep it open until the garbage collector came by).
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            (width, height) = (frame.PixelWidth, frame.PixelHeight);
            try
            {
                if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("System.Photo.Orientation") is ushort orientation)
                    rotation = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
            }
            catch (Exception) { /* no readable metadata */ }
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // the file isn't kept open
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.UriSource = uri;
        if (Math.Max(width, height) > maxPixels)
        {
            if (width >= height) image.DecodePixelWidth = maxPixels;
            else image.DecodePixelHeight = maxPixels;
        }
        image.EndInit();
        image.Freeze();
        if (rotation == 0) return image;
        var turned = new TransformedBitmap(image, new RotateTransform(rotation));
        turned.Freeze();
        return turned;
    }

    /// <summary>A picture is never blown up past its own size (small icons stay sharp and small).</summary>
    private static FrameworkElement Fit(Image image, double width, double height)
    {
        image.MaxWidth = width;
        image.MaxHeight = height;
        image.Margin = new Thickness(12);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private void ShowMedia(string path, int iconIndex, int version)
    {
        var audio = AudioTypes.Contains(Path.GetExtension(path));
        if (audio) ShowSummary(path, iconIndex, version); // the album art or icon, while it plays
        _media = new MediaElement
        {
            Source = new Uri(path),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(12),
            Visibility = audio ? Visibility.Collapsed : Visibility.Visible,
        };
        var media = _media;
        media.MediaFailed += (_, _) =>
        {
            if (version != _version) return;
            ClearContent();
            ShowSummary(path, iconIndex, version);
        };
        _content.Children.Add(media);
        media.Play();
    }

    private void ShowText(string path, int iconIndex, int version, bool onlyIfText = false)
    {
        Task.Run(() => ReadText(path, onlyIfText)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (version != _version) return;
            if (t.IsFaulted || t.Result is null)
            {
                ShowSummary(path, iconIndex, version);
                return;
            }
            var box = new TextBox
            {
                Text = t.Result,
                IsReadOnly = true,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10),
                Background = Brushes.Transparent,
            };
            box.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
            _content.Children.Add(box);
        }));
    }

    /// <summary>
    /// The beginning of a text file. With <paramref name="onlyIfText"/>, null for files that don't look
    /// like text (a NUL byte early on), so unknown binary files aren't shown as gibberish.
    /// </summary>
    internal static string? ReadText(string path, bool onlyIfText)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (onlyIfText)
        {
            var head = new byte[4096];
            var read = stream.Read(head, 0, head.Length);
            var utf16 = read >= 2 && ((head[0] == 0xFF && head[1] == 0xFE) || (head[0] == 0xFE && head[1] == 0xFF));
            if (!utf16 && Array.IndexOf(head, (byte)0, 0, read) >= 0) return null;
            stream.Position = 0;
        }
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MaxTextChars];
        var count = reader.ReadBlock(buffer, 0, buffer.Length);
        var text = new string(buffer, 0, count);
        return reader.EndOfStream ? text : text + Environment.NewLine + "…";
    }

    /// <summary>The font's name and a sample line at a few sizes. False if WPF can't read it.</summary>
    private bool ShowFont(string path)
    {
        try
        {
            if (Fonts.GetFontFamilies(new Uri(path)).FirstOrDefault() is not { } family) return false;
            var panel = new StackPanel { Margin = new Thickness(24, 16, 24, 16) };
            var name = family.FamilyNames.Values.FirstOrDefault() ?? Path.GetFileNameWithoutExtension(path);
            var title = new TextBlock { Text = name, FontSize = 22, Margin = new Thickness(0, 0, 0, 16) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
            panel.Children.Add(title);
            foreach (var size in new[] { 12, 18, 24, 36, 48, 72 })
            {
                var line = new TextBlock
                {
                    Text = Loc.Get("MagicLookFontSample"),
                    FontFamily = family,
                    FontSize = size,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 0, 6),
                };
                line.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
                panel.Children.Add(line);
            }
            _content.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void ShowWithHandler(string path, int iconIndex, int version)
    {
        var host = new PreviewHandlerHost { Margin = new Thickness(0) };
        _handler = host;
        _content.Children.Add(host);
        // The child window exists once the host is laid out.
        Dispatcher.BeginInvoke(() =>
        {
            if (version != _version || _handler != host) return;
            if (host.Open(path))
            {
                // Keys come back here (Esc, arrows); a click in the preview gives it the keyboard.
                Keyboard.Focus(this);
                return;
            }
            ClearContent();
            ShowText(path, iconIndex, version, onlyIfText: true);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The item's thumbnail (or big icon), its name, and the details below.</summary>
    private void ShowSummary(string path, int iconIndex, int version)
    {
        var image = new Image { Width = 256, Height = 256, Stretch = Stretch.Uniform, Source = ShellInfo.Icon(iconIndex, 256, VisualTreeHelper.GetDpi(this).DpiScaleX) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(image);
        var name = new TextBlock
        {
            Text = _name,
            FontSize = Theme.Scaled(16),
            Margin = new Thickness(0, 12, 0, 0),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        panel.Children.Add(name);
        _content.Children.Add(panel);

        if (!Thumbnails.MayHave(path)) return;
        Thumbnails.GetAsync(path, 256).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (version == _version && t.Status == TaskStatus.RanToCompletion && t.Result is { } thumbnail) image.Source = thumbnail;
        }), TaskScheduler.Default);
    }

    private void OnClosed()
    {
        _version++;
        ClearContent();
        if (_open == this) _open = null;
        OpenHandle = IntPtr.Zero;
        // The keyboard goes back where it was (the desktop, the search box…), unless the user moved on.
        var hwnd = new WindowInteropHelper(this).Handle;
        var now = GetForegroundWindow();
        if ((now == IntPtr.Zero || now == hwnd) && _keyboardFrom != IntPtr.Zero && IsWindow(_keyboardFrom))
            SetForegroundWindow(_keyboardFrom);
        _closed?.Invoke();
        MemoryTrim.Soon(TimeSpan.FromSeconds(3));
    }
}
