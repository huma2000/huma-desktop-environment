using System.Diagnostics;
using System.IO;
using System.Windows;
using Jardines.Models;
using Jardines.Native;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Jardines.Services;

public sealed class TrayIcon : IDisposable
{
    private readonly GardenManager _manager;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();

    public TrayIcon(GardenManager manager)
    {
        _manager = manager;
        _menu.Opening += (_, e) => { Build(); e.Cancel = false; };
        Build();

        _icon = new Forms.NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "Jardines",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _icon.DoubleClick += (_, _) => _manager.ToggleQuickHide();
    }

    private void Build()
    {
        _menu.Items.Clear();
        Add(Loc.Get("SettingsMenu"), () => Views.SettingsWindow.Open(_manager));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add(Loc.Get("NewGarden"), () => _manager.CreateGarden(Loc.Get("NewGarden")));
        Add(Loc.Get("NewPortal"), NewPortal);
        _menu.Items.Add(new Forms.ToolStripSeparator());

        if (_manager.ArrangeBlocked)
        {
            Add(Loc.Get("FixAutoArrange"), _manager.FixArrangeFlags);
            _menu.Items.Add(new Forms.ToolStripSeparator());
        }

        Add(Loc.Get(_manager.GardensHidden ? "ShowGardens" : "HideGardens"), _manager.ToggleQuickHide);

        var trigger = new Forms.ToolStripMenuItem(Loc.Get("QuickHideMenu"));
        foreach (var (key, value) in new[]
                 {
                     ("TriggerCtrl", QuickHideTrigger.CtrlDoubleClick),
                     ("TriggerShift", QuickHideTrigger.ShiftDoubleClick),
                     ("TriggerAlt", QuickHideTrigger.AltDoubleClick),
                     ("TriggerPlain", QuickHideTrigger.DoubleClick),
                     ("TriggerOff", QuickHideTrigger.Off),
                 })
        {
            trigger.DropDownItems.Add(new Forms.ToolStripMenuItem(Loc.Get(key), null, (_, _) =>
            {
                _manager.Config.QuickHideTrigger = value;
                _manager.RequestSave();
            }) { Checked = _manager.Config.QuickHideTrigger == value });
        }
        _menu.Items.Add(trigger);

        Check(Loc.Get("DrawToCreate"), _manager.Config.DrawToCreate, () =>
        {
            _manager.Config.DrawToCreate = !_manager.Config.DrawToCreate;
            _manager.RequestSave();
        });
        Check(Loc.Get("PushIconsAside"), _manager.Config.PushIconsAside, () =>
        {
            _manager.Config.PushIconsAside = !_manager.Config.PushIconsAside;
            _manager.RequestSave();
        });

        var snapping = new Forms.ToolStripMenuItem(Loc.Get("SnappingMenu"));
        SubCheck(snapping, Loc.Get("SnapToEdges"), () => _manager.Config.SnapToEdges, v => _manager.Config.SnapToEdges = v);
        SubCheck(snapping, Loc.Get("SnapToGardens"), () => _manager.Config.SnapToGardens, v => _manager.Config.SnapToGardens = v);
        SubCheck(snapping, Loc.Get("SnapToGrid"), () => _manager.Config.SnapToGrid, v => _manager.Config.SnapToGrid = v);
        snapping.DropDownItems.Add(new Forms.ToolStripMenuItem(Loc.Get("SnapHint")) { Enabled = false });
        _menu.Items.Add(snapping);

        var iconSize = new Forms.ToolStripMenuItem(Loc.Get("DesktopIconSize"));
        var currentSize = _manager.DesktopIconSize;
        foreach (var (key, px) in new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 96) })
        {
            iconSize.DropDownItems.Add(new Forms.ToolStripMenuItem(Loc.Get(key), null, (_, _) => _manager.SetDesktopIconSize(px))
            {
                Checked = currentSize == px,
            });
        }
        _menu.Items.Add(iconSize);

        var theme = new Forms.ToolStripMenuItem(Loc.Get("ThemeMenu"));
        foreach (var (key, value) in new[] { ("ThemeAuto", AppTheme.Auto), ("ThemeLight", AppTheme.Light), ("ThemeDark", AppTheme.Dark) })
        {
            theme.DropDownItems.Add(new Forms.ToolStripMenuItem(Loc.Get(key), null, (_, _) =>
            {
                _manager.Config.Theme = value;
                Theme.Apply(value);
                _manager.RequestSave();
            }) { Checked = _manager.Config.Theme == value });
        }
        _menu.Items.Add(theme);

        Add(Loc.Get("ApplyRules"), () =>
        {
            var n = _manager.ApplyRulesNow();
            _icon.ShowBalloonTip(2000, "Jardines", Loc.Format("RulesApplied", n), Forms.ToolTipIcon.Info);
        });

        var snapshots = new Forms.ToolStripMenuItem(Loc.Get("Snapshots"));
        snapshots.DropDownItems.Add(Loc.Get("SaveSnapshot"), null, (_, _) =>
        {
            _manager.SaveSnapshot();
            _icon.ShowBalloonTip(2000, "Jardines", Loc.Get("SnapshotSaved"), Forms.ToolTipIcon.Info);
        });
        var saved = _manager.Store.ListSnapshots().Take(15).ToList();
        if (saved.Count > 0) snapshots.DropDownItems.Add(new Forms.ToolStripSeparator());
        foreach (var file in saved)
        {
            snapshots.DropDownItems.Add(Loc.Format("RestoreSnapshot", Path.GetFileNameWithoutExtension(file)), null, (_, _) =>
            {
                if (Confirm(Loc.Get("ConfirmRestore")))
                    _manager.RestoreSnapshot(file);
            });
        }
        _menu.Items.Add(snapshots);

        var displays = new Forms.ToolStripMenuItem(Loc.Get("DisplayLayouts"));
        foreach (var line in _manager.Display.Describe().Split('\n'))
            displays.DropDownItems.Add(new Forms.ToolStripMenuItem(line) { Enabled = false });
        displays.DropDownItems.Add(new Forms.ToolStripMenuItem(Loc.Format("LayoutsRemembered", _manager.SavedLayoutCount)) { Enabled = false });
        displays.DropDownItems.Add(new Forms.ToolStripSeparator());
        displays.DropDownItems.Add(Loc.Get("ReapplyLayout"), null, (_, _) => _manager.ApplyDisplayLayout());
        displays.DropDownItems.Add(Loc.Get("ForgetLayouts"), null, (_, _) =>
        {
            if (Confirm(Loc.Get("ConfirmForgetLayouts")))
                _manager.ForgetOtherDisplayLayouts();
        });
        _menu.Items.Add(displays);

        _menu.Items.Add(new Forms.ToolStripSeparator());
        var language = new Forms.ToolStripMenuItem(Loc.Get("Language"));
        foreach (var (code, name) in new[] { (Loc.Automatic, Loc.Get("LanguageAuto")) }.Concat(Loc.Languages))
        {
            language.DropDownItems.Add(new Forms.ToolStripMenuItem(name, null, (_, _) => _manager.SetLanguage(code))
            {
                Checked = string.Equals(_manager.Config.Language, code, StringComparison.OrdinalIgnoreCase),
            });
        }
        _menu.Items.Add(language);
        Check(Loc.Get("StartWithWindows"), StartupRegistration.IsEnabled, () => StartupRegistration.Set(!StartupRegistration.IsEnabled));
        Add(Loc.Get("OpenSettingsFolder"), () => Process.Start(DesktopPaths.Explorer, _manager.Store.Folder));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add(Loc.Get("Exit"), () => Application.Current.Shutdown());
        Theme.StyleTrayMenu(_menu);
    }

    private void SubCheck(Forms.ToolStripMenuItem parent, string text, Func<bool> get, Action<bool> set) =>
        parent.DropDownItems.Add(new Forms.ToolStripMenuItem(text, null, (_, _) =>
        {
            set(!get());
            _manager.RequestSave();
        }) { Checked = get() });

    private void NewPortal()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChoosePortalFolder") };
        if (dlg.ShowDialog() != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        _manager.CreateGarden(string.IsNullOrEmpty(name) ? dlg.FolderName : name, GardenKind.Portal, dlg.FolderName);
    }

    private void Add(string text, Action action) => _menu.Items.Add(text, null, (_, _) => action());

    private void Check(string text, bool isChecked, Action toggle) =>
        _menu.Items.Add(new Forms.ToolStripMenuItem(text, null, (_, _) => toggle()) { Checked = isChecked });

    private static bool Confirm(string text) =>
        MessageBox.Show(text, "Jardines", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static Drawing.Icon CreateIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(Drawing.Color.Transparent);
            using var blue = new Drawing.SolidBrush(Drawing.Color.FromArgb(74, 144, 226));
            using var green = new Drawing.SolidBrush(Drawing.Color.FromArgb(96, 190, 120));
            g.FillRectangle(blue, 3, 3, 12, 12);
            g.FillRectangle(green, 17, 3, 12, 12);
            g.FillRectangle(green, 3, 17, 12, 12);
            g.FillRectangle(blue, 17, 17, 12, 12);
        }
        var hIcon = bmp.GetHicon();
        try
        {
            return (Drawing.Icon)Drawing.Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
