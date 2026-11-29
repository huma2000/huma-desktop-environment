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
    private readonly FenceManager _manager;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();

    public TrayIcon(FenceManager manager)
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
        Add("New fence", () => _manager.CreateFence("New Fence"));
        Add("New folder portal…", NewPortal);
        _menu.Items.Add(new Forms.ToolStripSeparator());

        if (_manager.ArrangeBlocked)
        {
            Add("⚠ Turn off desktop \"Auto arrange icons\" (needed for fences)", _manager.FixArrangeFlags);
            _menu.Items.Add(new Forms.ToolStripSeparator());
        }

        Add(_manager.FencesHidden ? "Show fences and icons" : "Hide fences and icons", _manager.ToggleQuickHide);

        var trigger = new Forms.ToolStripMenuItem("Quick-hide on the desktop");
        foreach (var (label, value) in new[]
                 {
                     ("Ctrl + double-click", QuickHideTrigger.CtrlDoubleClick),
                     ("Shift + double-click", QuickHideTrigger.ShiftDoubleClick),
                     ("Alt + double-click", QuickHideTrigger.AltDoubleClick),
                     ("Double-click (no key)", QuickHideTrigger.DoubleClick),
                     ("Off", QuickHideTrigger.Off),
                 })
        {
            trigger.DropDownItems.Add(new Forms.ToolStripMenuItem(label, null, (_, _) =>
            {
                _manager.Config.QuickHideTrigger = value;
                _manager.RequestSave();
            }) { Checked = _manager.Config.QuickHideTrigger == value });
        }
        _menu.Items.Add(trigger);

        Add("Apply sorting rules now", () =>
        {
            var n = _manager.ApplyRulesNow();
            _icon.ShowBalloonTip(2000, "Jardines", $"Sorted {n} item(s) into fences.", Forms.ToolTipIcon.Info);
        });

        var snapshots = new Forms.ToolStripMenuItem("Layout snapshots");
        snapshots.DropDownItems.Add("Save current layout", null, (_, _) =>
        {
            _manager.SaveSnapshot();
            _icon.ShowBalloonTip(2000, "Jardines", "Layout snapshot saved.", Forms.ToolTipIcon.Info);
        });
        var saved = _manager.Store.ListSnapshots().Take(15).ToList();
        if (saved.Count > 0) snapshots.DropDownItems.Add(new Forms.ToolStripSeparator());
        foreach (var file in saved)
        {
            snapshots.DropDownItems.Add("Restore " + Path.GetFileNameWithoutExtension(file), null, (_, _) =>
            {
                if (Confirm("Replace the current fences with this snapshot?"))
                    _manager.RestoreSnapshot(file);
            });
        }
        _menu.Items.Add(snapshots);

        var displays = new Forms.ToolStripMenuItem("Display layouts");
        foreach (var line in _manager.Display.Describe().Split('\n'))
            displays.DropDownItems.Add(new Forms.ToolStripMenuItem(line) { Enabled = false });
        displays.DropDownItems.Add(new Forms.ToolStripMenuItem($"{_manager.SavedLayoutCount} display setup(s) remembered") { Enabled = false });
        displays.DropDownItems.Add(new Forms.ToolStripSeparator());
        displays.DropDownItems.Add("Re-apply layout for this display setup", null, (_, _) => _manager.ApplyDisplayLayout());
        displays.DropDownItems.Add("Forget layouts of other display setups…", null, (_, _) =>
        {
            if (Confirm("Forget the fence positions saved for every display setup except the current one?"))
                _manager.ForgetOtherDisplayLayouts();
        });
        _menu.Items.Add(displays);

        _menu.Items.Add(new Forms.ToolStripSeparator());
        Check("Start with Windows", StartupRegistration.IsEnabled, () => StartupRegistration.Set(!StartupRegistration.IsEnabled));
        Add("Open settings folder", () => Process.Start("explorer.exe", _manager.Store.Folder));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add("Exit", () => Application.Current.Shutdown());
    }

    private void NewPortal()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder to show in a portal fence" };
        if (dlg.ShowDialog() != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        _manager.CreateFence(string.IsNullOrEmpty(name) ? dlg.FolderName : name, FenceKind.Portal, dlg.FolderName);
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
