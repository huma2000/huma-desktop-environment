using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// The phone, through Windows' Phone Link (<see cref="PhoneLink"/>): how much is unread on the face;
/// clicked, its battery and connection, a tab each for messages, calls, notifications and what's
/// recent, and ways into Phone Link.
/// </summary>
internal sealed class PhoneWidget : Widget
{
    private const string Phone = "\uE8EA";
    private const int MostOfEach = 30;
    private const double Wide = 340, ListHeight = 236;

    // Shared by every widget: read once for all, on another thread, every few seconds at most.
    private static volatile PhoneReading? _latest;
    private static DateTime _readAt;
    private static int _reading;

    private readonly TextBlock _glyph, _number;
    private readonly Border _badge;

    public PhoneWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph(Phone);
        _number = new TextBlock { FontSize = Math.Max(8, Math.Round(look.Size * 0.24)), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _number.SetResourceReference(TextBlock.ForegroundProperty, "Huma.AccentText");
        var side = Math.Max(12, Math.Round(look.Size * 0.4));
        _badge = new Border
        {
            MinWidth = side, Height = side, CornerRadius = new CornerRadius(side / 2), Padding = new Thickness(3, 0, 3, 0), Child = _number,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
        };
        _badge.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
        SetFace(new Grid { Width = look.Size, Height = look.Size, Children = { _glyph, _badge } });
    }

    protected override Action? Program => () => Open(PhoneLink.App);

    private static PhoneReading? Latest()
    {
        if (DateTime.UtcNow - _readAt >= TimeSpan.FromSeconds(3) && Interlocked.Exchange(ref _reading, 1) == 0)
        {
            Task.Run(() =>
            {
                try { _latest = PhoneLink.Read(); }
                catch (Exception ex) { Log.Error("Phone Link couldn't be read", ex); }
                finally
                {
                    _readAt = DateTime.UtcNow;
                    Volatile.Write(ref _reading, 0);
                }
            });
        }
        return _latest;
    }

    /// <summary>Out of the widget at once, and not back.</summary>
    private static void MarkRead(IEnumerable<PhoneItem> items)
    {
        var read = items.ToList();
        PhoneRead.Mark(read);
        if (_latest is { } latest) _latest = latest with { Items = latest.Items.Except(read).ToList() };
    }

    protected override void Update() => Show(Latest());

    internal void Show(PhoneReading? phone)
    {
        var unread = phone?.Unread ?? 0;
        _number.Text = unread > 99 ? "99+" : unread.ToString(Formats);
        _badge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        _glyph.Opacity = phone is { Installed: false } ? 0.4 : 1;
        var tip = phone is null or { Installed: false } ? KindName(WidgetKind.Phone) : string.Join("\n", new[]
        {
            phone.Card?.Name ?? KindName(WidgetKind.Phone),
            string.Join(" · ", new[] { phone.Card?.Status, phone.Card?.Battery is { } battery ? Loc.Format("WidgetPhoneBattery", battery) : null }.Where(t => t is not null)),
            unread > 0 ? Loc.Format("WidgetPhoneUnread", unread) : null,
        }.Where(t => !string.IsNullOrEmpty(t)));
        if (Equals(ToolTip, tip)) return;
        ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(this, tip);
    }

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetPhoneText", !Settings.CountsOnly, on => { Settings.CountsOnly = !on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetPhoneOpen"), () => Open(PhoneLink.App)));
    }

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = Wide };
        string? shown = null;
        var at = new Place();
        WidgetTicker.Follow(panel, () =>
        {
            var now = Latest();
            var signature = Signature(now);
            if (signature == shown) return; // a row isn't replaced under the pointer for nothing
            shown = signature;
            Fill(panel, now, Settings.CountsOnly, at);
        });
        return panel;
    }

    /// <summary>What the flyout shows, in short: it's filled again only when it changes.</summary>
    internal static string Signature(PhoneReading? phone) => phone is null ? "" :
        $"{phone.Installed}{phone.Unread}{phone.Card?.Name}|{phone.Card?.Status}|{phone.Card?.Battery}|{phone.Card?.ScreenUrl}|"
        + string.Join("|", phone.Items) + "|" + string.Join("|", phone.Card?.Recent.Select(r => $"{r.Title}{r.Detail}{r.Url}{r.Picture?.Length}") ?? Array.Empty<string>());

    /// <summary>Where the user is in the open flyout: kept when it's filled again.</summary>
    internal sealed class Place
    {
        /// <summary>The tab clicked ("WidgetPhoneCalls"); null: none yet, so the first with something in it.</summary>
        public string? Tab;
        public readonly Dictionary<string, double> Scrolled = new();
    }

    internal static void Fill(StackPanel panel, PhoneReading? phone, bool countsOnly, Place at)
    {
        panel.Children.Clear();
        if (phone is null)
        {
            panel.Children.Add(Line(KindName(WidgetKind.Phone)));
            return;
        }
        if (!phone.Installed)
        {
            panel.Children.Add(Line(Loc.Get("WidgetPhoneMissing")));
            panel.Children.Add(Link(Loc.Get("WidgetPhoneGet"), () => Launch.Open("ms-windows-store://pdp/?ProductId=9NMPJ99VJBWV")));
            return;
        }
        panel.Children.Add(new TextBlock { Text = phone.Card?.Name ?? KindName(WidgetKind.Phone), FontSize = Theme.FontSize + 2, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (phone.Card is null) panel.Children.Add(Line(Loc.Get("WidgetPhoneNoCard"), 0.8));
        else if (phone.Card.Status is { } status) panel.Children.Add(Line(status, 0.8));
        if (phone.Card?.Battery is { } battery)
        {
            panel.Children.Add(Line(Loc.Format("WidgetPhoneBattery", battery), 0.8));
            var bar = Bar(Wide, 4, battery <= 15 ? Theme.Brush(ThemeColor.Attention) : Accent, FlyoutTrack);
            bar.Track.Margin = new Thickness(0, 4, 0, 0);
            Fill(bar, battery / 100.0);
            panel.Children.Add(bar.Track);
        }

        // All in one row, a little smaller if they don't fit (many unread, long words, larger text).
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var shown = new ContentControl { Focusable = false };
        var choices = new List<(string Key, bool Any, Action<bool> Choose)>();
        Section(PhoneItemKind.Message, "WidgetPhoneMessages", "WidgetPhoneNoMessages", PhoneLink.Messages);
        Section(PhoneItemKind.Call, "WidgetPhoneCalls", "WidgetPhoneNoCalls", PhoneLink.Calls);
        Section(PhoneItemKind.Notification, "WidgetPhoneNotifications", "WidgetPhoneNothing", PhoneLink.App);
        if (!countsOnly)
        {
            var recent = phone.Card?.Recent ?? Array.Empty<PhoneRecent>();
            Tab("WidgetPhoneRecent", 0, recent.Count > 0, recent.Count == 0
                ? new[] { Line(Loc.Get("WidgetPhoneNoRecent"), 0.8) }
                : recent.Take(MostOfEach).Select(r => Row(r.Title, r.Detail, "", r.Url, Picture(r.Picture))));
        }
        var chosen = choices.FindIndex(c => c.Key == at.Tab);
        if (chosen < 0) chosen = Math.Max(0, choices.FindIndex(c => c.Any));
        Choose(choices[chosen].Key);
        panel.Children.Add(new Viewbox { Child = tabs, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) });
        var line = new Border { Height = 1, Background = FlyoutTrack };
        panel.Children.Add(line);
        panel.Children.Add(shown);
        // The button's number counts what's unread in Phone Link, also what's no longer in Windows' list.
        if (phone.Unread > phone.Items.Count) panel.Children.Add(Below(Line(Loc.Format("WidgetPhoneUnread", phone.Unread), 0.8), 6));

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        void Way(string key, string url)
        {
            var button = new Button { Content = Loc.Get(key), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(8, 3, 8, 3) };
            button.Click += (_, _) => Go(url);
            buttons.Children.Add(button);
        }
        Way("WidgetPhoneMessages", PhoneLink.Messages);
        Way("WidgetPhoneCalls", PhoneLink.Calls);
        Way("WidgetPhonePhotos", PhoneLink.Photos);
        if (phone.Card?.ScreenUrl is { } screen) Way("WidgetPhoneScreen", screen);
        Way("WidgetPhoneSend", PhoneLink.SendFiles);
        panel.Children.Add(buttons);

        void Section(PhoneItemKind kind, string key, string none, string all)
        {
            var items = phone.Items.Where(i => i.Kind == kind).ToList();
            var rows = new List<FrameworkElement>();
            if (items.Count == 0) rows.Add(Line(Loc.Get(none), 0.8));
            else
            {
                if (kind == PhoneItemKind.Message) rows.Add(MarkLink(() => MarkRead(items)));
                if (countsOnly) rows.Add(Line(Loc.Format("WidgetPhoneNew", items.Count)));
                else
                {
                    foreach (var item in items.Take(MostOfEach))
                        rows.Add(Row(item.Title, item.Text, Moment(item.When), item.Url, null, kind == PhoneItemKind.Message ? () => MarkRead(PhoneRead.Conversation(item, items)) : null));
                    if (items.Count > MostOfEach) rows.Add(Row(Loc.Format("WidgetPhoneMore", items.Count - MostOfEach), "", "", all, null));
                }
            }
            Tab(key, items.Count, items.Count > 0, rows);
        }

        void Tab(string key, int count, bool any, IEnumerable<FrameworkElement> rows)
        {
            var list = new StackPanel { Margin = new Thickness(8, 6, 8, 4) }; // room for a row's highlight, wider than its words
            foreach (var row in rows) list.Children.Add(row);
            var scroll = new ScrollViewer
            {
                Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
                // The same whatever tab is shown: the flyout grows upwards, and its tabs would move from under the pointer.
                Height = countsOnly ? 64 : ListHeight,
            };
            scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(at.Scrolled.GetValueOrDefault(key));
            scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) at.Scrolled[key] = e.VerticalOffset; };
            // Not a TabControl: it would take the keyboard from the window the user works in.
            var words = new TextBlock { Text = count > 0 ? $"{Loc.Get(key)} ({count})" : Loc.Get(key) };
            var mark = new Border { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 4, 0, 0), Background = Accent };
            var tab = Rounded(new Border { Padding = new Thickness(7, 4, 7, 0), Margin = new Thickness(0, 0, 2, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new StackPanel { Children = { words, mark } } });
            System.Windows.Automation.AutomationProperties.SetName(tab, words.Text);
            tab.MouseEnter += (_, _) => tab.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
            tab.MouseLeave += (_, _) => tab.Background = Brushes.Transparent;
            tab.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                at.Tab = key;
                Choose(key);
            };
            tabs.Children.Add(tab);
            choices.Add((key, any, on =>
            {
                mark.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                words.SetResourceReference(TextBlock.ForegroundProperty, on ? "Huma.MenuForeground" : "Huma.MenuDisabled");
                if (on) shown.Content = scroll;
            }));
        }

        void Choose(string key)
        {
            foreach (var choice in choices) choice.Choose(choice.Key == key);
        }
    }

    /// <summary>Messages read on the phone or in Phone Link, which can't always be told: the user says so.</summary>
    private static TextBlock MarkLink(Action mark)
    {
        var link = new TextBlock { Text = Loc.Get("WidgetPhoneMarkRead"), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right };
        link.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Accent");
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            mark();
            link.IsEnabled = false;
            link.Opacity = 0.4; // until the flyout is filled again, within a second
        };
        return link;
    }

    /// <summary>A line as wide as the flyout.</summary>
    private static new TextBlock Line(string text, double opacity = 1)
    {
        var line = Widget.Line(text, opacity);
        line.MaxWidth = Wide;
        return line;
    }

    private static TextBlock Below(TextBlock line, double top)
    {
        line.Margin = new Thickness(0, top, 0, 0);
        return line;
    }

    /// <summary>The time today, the date before.</summary>
    private static string Moment(DateTime when) => when.ToString(when.Date == DateTime.Today ? "t" : "m", Formats);

    private static void Go(string url)
    {
        WidgetFlyout.CloseNow();
        Open(url);
    }

    private static Border Row(string title, string text, string when, string url, ImageSource? picture, Action? opened = null)
    {
        var top = new DockPanel();
        if (when.Length > 0)
        {
            var time = Line(when, 0.7);
            time.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(time, Dock.Right);
            top.Children.Add(time);
        }
        top.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var words = new StackPanel { Children = { top } };
        if (text.Length > 0)
        {
            var line = Math.Ceiling(Theme.FontSize * 1.4);
            words.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = line, MaxHeight = line * 2 });
        }
        var content = new DockPanel();
        if (picture is not null)
        {
            var view = new Image { Source = picture, Width = 28, Height = 28, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(view, Dock.Left);
            content.Children.Add(view);
        }
        content.Children.Add(words);
        var row = Rounded(new Border { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(-8, 0, -8, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = content });
        System.Windows.Automation.AutomationProperties.SetName(row, $"{title} {text}");
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            opened?.Invoke();
            Go(url);
        };
        return row;
    }

    private static ImageSource? Picture(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 56;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // not a picture WPF reads (an SVG)
        }
    }
}
