using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MagicStart.Services;

namespace MagicStart.Views;

/// <summary>
/// Start as a cascading menu, as BeOS's and Haiku's Deskbar opens from its leaf: a search (the full
/// Start), the apps with their folders as submenus, the settings, and the account and power
/// entries. The menus draw as the theme's decor draws menus. The apps are read when the menu opens,
/// each submenu filled (with icons) only when it first opens.
/// </summary>
internal sealed class StartLeafMenu
{
    private const int IconSize = 16;
    private readonly StartMenu _menu;
    private ContextMenu? _open;

    public StartLeafMenu(StartMenu menu) => _menu = menu;

    public bool IsOpen => _open is { IsOpen: true };

    /// <summary>Closed by the menu itself (picked, or a click elsewhere).</summary>
    public event Action? Closed;

    public void Close()
    {
        if (_open is not null) _open.IsOpen = false;
    }

    /// <summary>Opens beside <paramref name="origin"/> (a dock's start button), or at the pointer.</summary>
    public async void Show(ActionOrigin? origin)
    {
        try
        {
            // What's remembered at once, read again behind for the next time.
            var apps = _menu.Memory.Apps;
            var reading = InstalledApps.ReadAsync();
            if (apps.Count == 0) _menu.Memory.Apps = apps = await reading;
            else _ = reading.ContinueWith(t => { if (t.Result.Count > 0) _menu.Memory.Apps = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
            var menu = new ContextMenu();
            Item(menu, Loc.Get("StartLeafSearch"), () => _menu.ShowFull(origin));
            menu.Items.Add(new Separator());

            var all = new MenuItem { Header = Loc.Get("StartLeafApps") };
            var entries = StartList.Items(apps, _menu.Settings.NewApps).OrderBy(StartList.NameOf, StartList.Names).ToList();
            Fill(all, () =>
            {
                foreach (var entry in entries)
                {
                    if (entry is StartFolder folder)
                    {
                        var sub = new MenuItem { Header = Header(null, folder.Name) };
                        Fill(sub, () =>
                        {
                            foreach (var app in folder.Apps) sub.Items.Add(AppItem(app.App));
                        });
                        all.Items.Add(sub);
                    }
                    else if (entry is StartApp app) all.Items.Add(AppItem(app.App));
                }
            });
            menu.Items.Add(all);
            menu.Items.Add(new Separator());
            Item(menu, Loc.Get("StartWindowsSettings"), () => Launch.Open("ms-settings:"));
            Item(menu, Loc.Get("StartFileManager"), () => Launch.Explorer(""));
            Item(menu, Loc.Get("StartHumaSettings"), () => HumaSettings.Open());
            menu.Items.Add(new Separator());

            var account = new MenuItem { Header = Account.Name() };
            Item(account, Loc.Get("StartAccountSettings"), () => Launch.Open("ms-settings:accounts"));
            account.Items.Add(new Separator());
            Item(account, Loc.Get("StartLock"), Power.Lock);
            Item(account, Loc.Get("StartSignOut"), Power.SignOut);
            Item(account, Loc.Get("StartSwitchUser"), Power.SwitchUser);
            menu.Items.Add(account);
            Item(menu, Loc.Get("StartSleep"), Power.Sleep);
            if (Power.CanHibernate) Item(menu, Loc.Get("StartHibernate"), Power.Hibernate);
            Item(menu, Loc.Get("StartRestart"), Power.Restart);
            Item(menu, Loc.Get("StartShutDown"), Power.ShutDown);

            if (origin is { } from)
            {
                menu.Placement = from.Edge switch
                {
                    Dock.Top => PlacementMode.Bottom,
                    Dock.Left => PlacementMode.Right,
                    Dock.Right => PlacementMode.Left,
                    _ => PlacementMode.Top,
                };
                menu.PlacementRectangle = from.Bounds; // on the screen: there's no target
            }
            else menu.Placement = PlacementMode.MousePoint;
            // Opened from a dock (which never takes the focus): the menu takes it, for the keys.
            menu.Opened += (_, _) =>
            {
                if (PresentationSource.FromVisual(menu) is System.Windows.Interop.HwndSource source)
                {
                    LoneWinKey.AllowForeground();
                    NativeMethods.SetForegroundWindow(source.Handle);
                    menu.Focus();
                }
            };
            menu.Closed += (_, _) =>
            {
                if (_open == menu) _open = null;
                Closed?.Invoke();
            };
            _open = menu;
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Start menu as a menu failed", ex);
        }
    }

    /// <summary>A submenu filled the first time it opens (an empty item keeps its arrow until then).</summary>
    private static void Fill(MenuItem parent, Action fill)
    {
        var filled = false;
        parent.Items.Add(new MenuItem { Header = "…", IsEnabled = false });
        parent.SubmenuOpened += (_, e) =>
        {
            if (filled || e.OriginalSource != parent) return;
            filled = true;
            parent.Items.Clear();
            fill();
        };
    }

    private MenuItem AppItem(InstalledApp app)
    {
        var image = new Image { Width = IconSize, Height = IconSize };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var item = new MenuItem { Header = Header(image, app.Name) };
        item.Loaded += async (_, _) =>
        {
            if (image.Source is not null) return;
            var pixels = (int)Math.Ceiling(IconSize * VisualTreeHelper.GetDpi(item).DpiScaleX);
            image.Source = await InstalledApps.IconAsync(app.Id, new[] { 16, 24, 32, 48 }.FirstOrDefault(p => p >= pixels, 48));
        };
        item.Click += (_, _) =>
        {
            if (StartList.Opened(_menu.Settings, app.Id)) _menu.Save();
            HumaActions.Run(new HumaAction { Kind = HumaActionKind.Open, Target = app.OpenPath });
        };
        return item;
    }

    private static object Header(Image? icon, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon ?? (UIElement)new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = IconSize - 2,
            Width = IconSize, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static void Item(ItemsControl parent, string text, Action run)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) =>
        {
            try { run(); }
            catch (Exception ex) { Log.Error($"{text} from Start failed", ex); }
        };
        parent.Items.Add(item);
    }
}
