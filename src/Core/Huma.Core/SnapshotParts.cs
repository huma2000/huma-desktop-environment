using System.Text.Json.Nodes;

namespace Huma.Core;

/// <summary>
/// Layout snapshots belong to the gardens module (its settings save and restore them); what other
/// modules lay out on the desktop (the docks' desktop widgets) goes into them too, as named parts.
/// Restoring a snapshot without a part (an older one, or made with that module off) leaves that
/// part as it is.
/// </summary>
public static class SnapshotParts
{
    private static readonly Dictionary<string, (Func<JsonNode?> Save, Action<JsonNode> Restore)> Parts = new();

    /// <summary>A module's part: what to keep in a snapshot, and how to put it back.</summary>
    public static void Register(string name, Func<JsonNode?> save, Action<JsonNode> restore) => Parts[name] = (save, restore);

    public static void Unregister(string name) => Parts.Remove(name);

    /// <summary>Every module's part as it is now; null when no module has one.</summary>
    public static Dictionary<string, JsonNode>? SaveAll()
    {
        var all = new Dictionary<string, JsonNode>();
        foreach (var (name, part) in Parts)
        {
            try
            {
                if (part.Save() is { } node) all[name] = node;
            }
            catch (Exception ex)
            {
                Log.Error($"The {name} part couldn't be kept in the snapshot", ex);
            }
        }
        return all.Count == 0 ? null : all;
    }

    /// <summary>Puts back the parts a snapshot has, for the modules running now.</summary>
    public static void RestoreAll(IReadOnlyDictionary<string, JsonNode>? saved)
    {
        if (saved is null) return;
        foreach (var (name, node) in saved)
        {
            if (!Parts.TryGetValue(name, out var part)) continue;
            try
            {
                part.Restore(node);
            }
            catch (Exception ex)
            {
                Log.Error($"The {name} part of the snapshot couldn't be restored", ex);
            }
        }
    }
}
