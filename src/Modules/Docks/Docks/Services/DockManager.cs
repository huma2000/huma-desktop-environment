using System.ComponentModel;
using System.IO;
using System.Windows;
using Docks.Models;
using Docks.Views;
using Microsoft.Win32;

namespace Docks.Services;

/// <summary>The docks: their settings, their windows, and every change to them (saved at once).</summary>
internal sealed class DockManager : IDisposable
{
    private readonly DocksStore _store;
    private readonly Dictionary<string, DockWindow> _windows = new();

    public DockManager(DocksStore store)
    {
        _store = store;
        Config = store.Load();
    }

    public DocksConfig Config { get; }

    /// <summary>A dock was added or removed (the settings page lists them again).</summary>
    public event Action? DocksChanged;

    /// <summary>Shows every dock, and follows changes of screens and of the work area.</summary>
    public void Start()
    {
        foreach (var dock in Config.Docks) Show(dock);
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
    }

    private void Show(DockSettings dock)
    {
        var window = new DockWindow(this, dock);
        _windows[dock.Id] = window;
        window.Show();
    }

    public DockSettings AddDock()
    {
        var number = 1;
        while (Config.Docks.Any(d => d.Name == Loc.Format("DockDefaultName", number))) number++;
        var dock = new DockSettings { Name = Loc.Format("DockDefaultName", number) };
        Config.Docks.Add(dock);
        Save();
        Show(dock);
        DocksChanged?.Invoke();
        return dock;
    }

    public void RemoveDock(DockSettings dock)
    {
        if (_windows.Remove(dock.Id, out var window)) window.Close();
        Config.Docks.Remove(dock);
        Save();
        DocksChanged?.Invoke();
    }

    /// <summary>A dock's settings changed: saved, and its window updated.</summary>
    public void Changed(DockSettings dock)
    {
        Save();
        if (_windows.TryGetValue(dock.Id, out var window)) window.Refresh();
    }

    /// <summary>Adds files, folders or programs (dropped or picked) at <paramref name="index"/> (-1: the end).</summary>
    public void AddItems(DockSettings dock, IEnumerable<string> paths, int index = -1)
    {
        var items = paths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new DockItem { Action = new HumaAction { Kind = HumaActionKind.Open, Target = p } })
            .ToList();
        if (items.Count == 0) return;
        if (index < 0 || index > dock.Items.Count) index = dock.Items.Count;
        dock.Items.InsertRange(index, items);
        Changed(dock);
    }

    public void AddSeparator(DockSettings dock)
    {
        dock.Items.Add(new DockItem { Kind = DockItemKind.Separator });
        Changed(dock);
    }

    public void RemoveItem(DockSettings dock, DockItem item)
    {
        dock.Items.Remove(item);
        Changed(dock);
    }

    /// <summary>The folder an item's file is in, with the file selected.</summary>
    public static void OpenLocation(DockItem item)
    {
        if (item.Action?.Target is { } path && (File.Exists(path) || Directory.Exists(path)))
            Launch.Explorer($"/select,\"{path}\"");
    }

    private void Save() => _store.Save(Config);

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.InvokeAsync(PlaceAll);

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea)) PlaceAll();
    }

    private void PlaceAll()
    {
        foreach (var window in _windows.Values) window.Place();
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        foreach (var window in _windows.Values) window.Close();
        _windows.Clear();
    }
}
