using System.IO;
using System.Text.Json;

namespace Huma.Core.Native;

/// <summary>
/// Which of the phone's messages were read. Phone Link leaves a message's notification in Windows'
/// list for days, read or not, and doesn't say which were; so it's told by its number of unread
/// (none: all were; fewer than the messages: the older ones were), and by what's opened or marked in
/// the widget. Only the notifications' numbers are kept (<c>phone-read.json</c>), nothing of what they say.
/// </summary>
public static class PhoneRead
{
    private const int MostKept = 500;
    /// <summary>A message this much older than the number is surely counted in it: one just arriving may not be yet.</summary>
    private static readonly TimeSpan Counted = TimeSpan.FromMinutes(1);

    private static readonly Lock Gate = new();
    private static HashSet<long>? _read;
    private static bool _numberSeen;

    private static string FilePath => Path.Combine(HumaPaths.DataFolder, "phone-read.json");

    /// <summary>Goes up with each change by <see cref="Mark"/>.</summary>
    public static int Version { get; private set; }

    public static void Mark(IEnumerable<PhoneItem> items)
    {
        lock (Gate)
        {
            var read = _read ??= Load();
            var before = read.Count;
            read.UnionWith(items.Select(i => i.Id));
            if (read.Count == before) return;
            Version++;
            Save(read);
        }
    }

    /// <summary>The items without the messages already read.</summary>
    internal static List<PhoneItem> Unread(IReadOnlyList<PhoneItem> items, (int Value, DateTime At)? number)
    {
        lock (Gate)
        {
            // No number: it was taken away (all read), or Phone Link is set not to show one, which says nothing.
            if (number is not null) _numberSeen = true;
            else if (_numberSeen) number = (0, DateTime.Now);
            var read = _read ??= Load();
            var before = read.Count;
            read.UnionWith(ReadBy(items.Where(i => !read.Contains(i.Id)), number).ToList());
            if (read.Count != before) Save(read);
            return items.Where(i => !read.Contains(i.Id)).ToList();
        }
    }

    /// <summary>The messages the number of unread says were read: the older ones beyond it.</summary>
    public static IEnumerable<long> ReadBy(IEnumerable<PhoneItem> items, (int Value, DateTime At)? number) => number is not { } n ? [] :
        items.Where(i => i.Kind == PhoneItemKind.Message && i.When < n.At - Counted).OrderByDescending(i => i.When).Skip(n.Value).Select(i => i.Id);

    /// <summary>The messages of the same conversation as <paramref name="message"/>, itself included.</summary>
    public static IEnumerable<PhoneItem> Conversation(PhoneItem message, IEnumerable<PhoneItem> items) =>
        items.Where(i => i.Id == message.Id || (i.Kind == PhoneItemKind.Message && Thread(i.Url) is { } thread && thread == Thread(message.Url)));

    private static string? Thread(string url) => url[(url.IndexOf('?') + 1)..].Split('&')
        .FirstOrDefault(p => p.StartsWith("threadid=", StringComparison.OrdinalIgnoreCase) && p.Length > "threadid=".Length);

    private static HashSet<long> Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<HashSet<long>>(File.ReadAllText(FilePath)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private static void Save(HashSet<long> read)
    {
        try
        {
            Directory.CreateDirectory(HumaPaths.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(read.OrderDescending().Take(MostKept)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Which of the phone's messages were read couldn't be saved", ex);
        }
    }
}
