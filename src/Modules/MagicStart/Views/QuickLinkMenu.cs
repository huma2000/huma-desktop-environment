using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MagicStart.Services;

namespace MagicStart.Views;

/// <summary>
/// HUMA's Win+X menu (Windows calls it the Quick Link menu): the same entries as Windows' own, in
/// its order and with its letters, drawn as HUMA's menus are. Opened by Win+X and by a right-click
/// on a dock's start button; next to the start button when there is one.
/// </summary>
internal sealed class QuickLinkMenu
{
    private readonly StartMenu _menu;
    private ContextMenu? _open;

    public QuickLinkMenu(StartMenu menu) => _menu = menu;

    public void Close()
    {
        if (_open is not null) _open.IsOpen = false;
    }

    /// <summary>Opens beside <paramref name="origin"/> (a dock's start button), or at the bottom left of the main screen; closes it if it's open.</summary>
    public void Toggle(ActionOrigin? origin)
    {
        if (_open is { IsOpen: true })
        {
            Close();
            return;
        }
        try
        {
            var menu = Build();
            if (origin is { } from)
            {
                menu.Placement = from.Edge switch
                {
                    Dock.Top => PlacementMode.Bottom,
                    Dock.Left => PlacementMode.Right,
                    Dock.Right => PlacementMode.Left,
                    _ => PlacementMode.Top,
                };
                menu.PlacementRectangle = from.Bounds;
            }
            else
            {
                // Where Windows' opens without a taskbar button to open by: the main screen's bottom left.
                var area = SystemParameters.WorkArea;
                menu.Placement = PlacementMode.Top;
                menu.PlacementRectangle = new Rect(area.Left + 8, area.Bottom, 1, 1);
            }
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
            };
            _open = menu;
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Win+X menu failed", ex);
        }
    }

    private ContextMenu Build()
    {
        var menu = new ContextMenu();
        foreach (var group in QuickLinks.Groups(Power.CanHibernate))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var link in group) menu.Items.Add(Item(link));
        }
        return menu;
    }

    private MenuItem Item(QuickLink link)
    {
        var item = new MenuItem { Header = Loc.Get(link.Key) };
        if (link.Sub is { } sub)
        {
            foreach (var inner in sub) item.Items.Add(Item(inner));
            return item;
        }
        item.Click += (_, _) =>
        {
            try { Run(link); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }) { } // "run as administrator" declined
            catch (Exception ex) { Log.Error($"{link.Key} from the Win+X menu failed", ex); }
        };
        return item;
    }

    private void Run(QuickLink link)
    {
        switch (link.Kind)
        {
            case QuickLinkKind.Open: Launch.Open(link.Target!); break;
            case QuickLinkKind.Terminal: Launch.Open(QuickLinks.Terminal()); break;
            case QuickLinkKind.TerminalAdmin: Launch.OpenElevated(QuickLinks.Terminal()); break;
            case QuickLinkKind.Explorer: Launch.Explorer(""); break;
            case QuickLinkKind.Search: _menu.Search(null); break;
            case QuickLinkKind.Run: QuickLinks.RunDialog(); break;
            case QuickLinkKind.Desktop: HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Win+D" }); break;
            case QuickLinkKind.SignOut: Power.SignOut(); break;
            case QuickLinkKind.Sleep: Power.Sleep(); break;
            case QuickLinkKind.Hibernate: Power.Hibernate(); break;
            case QuickLinkKind.ShutDown: Power.ShutDown(); break;
            case QuickLinkKind.Restart: Power.Restart(); break;
        }
    }
}
