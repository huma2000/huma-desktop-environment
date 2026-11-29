using System.IO;

namespace Jardines.Services;

/// <summary>
/// Keeps fenced desktop items from also showing on the native desktop by toggling their
/// Hidden attribute. Every file we touch is tracked so it can always be restored.
/// </summary>
public sealed class DesktopItems
{
    public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static readonly string PublicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    private readonly HashSet<string> _hidden;
    private readonly List<string> _persisted;

    public DesktopItems(List<string> persistedHiddenList)
    {
        _persisted = persistedHiddenList;
        _hidden = new HashSet<string>(persistedHiddenList, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<string> Tracked => _hidden;

    public static bool IsOnDesktop(string path)
    {
        var parent = Path.GetDirectoryName(path.TrimEnd('\\'));
        return parent is not null &&
               (parent.Equals(UserDesktop, StringComparison.OrdinalIgnoreCase) ||
                parent.Equals(PublicDesktop, StringComparison.OrdinalIgnoreCase));
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public void Hide(string path)
    {
        if (!IsOnDesktop(path) || !Exists(path)) return;
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.Hidden) == 0)
            {
                // Only take ownership of files that weren't hidden already.
                File.SetAttributes(path, attrs | FileAttributes.Hidden);
                Track(path);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // e.g. Public desktop items without admin rights: they stay visible natively.
            Log.Error($"Could not hide {path}", ex);
        }
    }

    public void Unhide(string path)
    {
        if (!_hidden.Contains(path)) return;
        try
        {
            if (Exists(path))
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Log.Error($"Could not unhide {path}", ex);
        }
        Untrack(path);
    }

    public void Renamed(string oldPath, string newPath)
    {
        if (!_hidden.Contains(oldPath)) return;
        Untrack(oldPath);
        Track(newPath);
    }

    public void Forget(string path) => Untrack(path);

    public void UnhideAll()
    {
        foreach (var p in _hidden.ToList()) Unhide(p);
    }

    private void Track(string path)
    {
        if (_hidden.Add(path)) _persisted.Add(path);
    }

    private void Untrack(string path)
    {
        if (_hidden.Remove(path)) _persisted.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
