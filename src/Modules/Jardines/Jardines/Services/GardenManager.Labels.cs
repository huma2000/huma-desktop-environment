using Jardines.Models;
using Jardines.Native;
using Jardines.Views;

namespace Jardines.Services;

/// <summary>
/// Colored labels on items (v0.19), from an item's menu or by a rule. Gardens that draw their items
/// draw the label behind the item; for real desktop icons, the garden's backdrop (behind the icons)
/// draws it under the icon's cell. Loose desktop icons keep their label but don't show it.
/// </summary>
public sealed partial class GardenManager
{
    /// <summary>Gardens whose backdrop showed labels at the last look (they repaint when the labels go).</summary>
    private readonly HashSet<Guid> _labeledBackdrops = new();

    public ItemLabel LabelOf(string path) => Config.Labels.GetValueOrDefault(path);

    /// <summary>Gives items a label (None takes it away).</summary>
    public void SetLabel(IEnumerable<string> paths, ItemLabel label)
    {
        var changed = false;
        foreach (var path in paths)
        {
            if (label == ItemLabel.None) changed |= Config.Labels.Remove(path);
            else if (LabelOf(path) != label)
            {
                Config.Labels[path] = label;
                changed = true;
            }
        }
        if (!changed) return;
        foreach (var v in _views.Values)
        {
            v.Window.OnLabelsChanged();
            UpdateBackdrop(v);
        }
        RequestSave();
    }

    /// <summary>
    /// The labels a garden of real desktop icons paints behind them: the cells of its labeled icons
    /// that are inside it now (not parked, not scrolled away).
    /// </summary>
    private BackdropLabel[]? LabelCells(GardenWindow w)
    {
        var f = w.Model;
        if (Config.Labels.Count == 0 || f.Kind != GardenKind.Standard || f.DrawsItems || _snapshot is not { } snap
            || w.GardenRectPx is not { } r) return null;
        List<BackdropLabel>? cells = null;
        foreach (var name in f.Items)
        {
            if (!Config.Labels.TryGetValue(name, out var label) || !snap.ByName.TryGetValue(name, out var icon)) continue;
            var cell = IconParking.Cell(snap, icon.Position);
            if (cell.Left < r.Left || cell.Top < r.Top || cell.Right > r.Right || cell.Bottom > r.Bottom) continue;
            (cells ??= new()).Add(new BackdropLabel(cell, ItemLabels.DrawingColor(label, 200)));
        }
        return cells?.ToArray();
    }

    /// <summary>After a look at the icons: labeled icons may have moved, so their gardens repaint (only if something changed).</summary>
    private void RefreshLabelBackdrops()
    {
        if (Config.Labels.Count == 0 && _labeledBackdrops.Count == 0) return;
        foreach (var v in _views.Values)
        {
            var f = v.Window.Model;
            var has = Config.Labels.Count > 0 && f.Kind == GardenKind.Standard && !f.DrawsItems && f.Items.Any(Config.Labels.ContainsKey);
            if (!has && !_labeledBackdrops.Remove(f.Id)) continue;
            if (has) _labeledBackdrops.Add(f.Id);
            UpdateBackdrop(v); // the backdrop only repaints if the labels' cells changed
        }
    }

    /// <summary>The full path of a garden's picture, if it has one that's kept.</summary>
    public string? PicturePath(GardenModel f) => GardenPictures.FullPath(f.Picture, Store.Folder);

    /// <summary>Gives a garden a picture as its background (a file anywhere: it is copied into the settings folder).</summary>
    public void SetPicture(GardenModel f, string? source, PictureFit fit)
    {
        f.Picture = source is null ? null : GardenPictures.Import(source, Store.Folder);
        f.PictureFit = fit;
        ApplyGardenSettings(f, relayout: false);
        UpdatePictureUsage();
        RequestSave();
    }

    private bool _pictureInUse;

    /// <summary>When no garden shows a picture any more, the loaded pictures are let go.</summary>
    private void UpdatePictureUsage()
    {
        var inUse = Config.Gardens.Any(g => g.Picture is not null) || Config.PageWallpapers.Any(p => p is not null);
        if (_pictureInUse && !inUse)
        {
            _backdrops.ReleasePictures();
            GardenPictures.Release();
        }
        _pictureInUse = inUse;
    }
}
