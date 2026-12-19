using System.Data.OleDb;

namespace MagicStart.Services;

/// <summary>
/// Files and folders whose names match, from Windows Search's index (what File Explorer's search
/// box uses): asked through its OLE DB provider, so nothing is crawled here and it's fast. Only
/// what's indexed is found; if the Windows Search service is off, nothing is.
/// </summary>
internal static class FileSearch
{
    private const string Connection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    /// <summary>A file or folder found: its name as shown and its full path.</summary>
    public sealed record Found(string Name, string Path);

    /// <summary>At most <paramref name="count"/> files or folders with a word of their name starting with <paramref name="query"/>, most recently changed first.</summary>
    public static Task<IReadOnlyList<Found>> FindAsync(string query, int count, CancellationToken cancel) => Task.Run<IReadOnlyList<Found>>(() =>
    {
        var words = Words(query);
        if (words.Count == 0) return Array.Empty<Found>();
        var found = new List<Found>();
        try
        {
            using var connection = new OleDbConnection(Connection);
            connection.Open();
            cancel.ThrowIfCancellationRequested();
            using var command = new OleDbCommand(Query(words, count), connection);
            using var reader = command.ExecuteReader();
            while (reader is not null && reader.Read() && found.Count < count)
            {
                cancel.ThrowIfCancellationRequested();
                if (reader.GetValue(0) is string path && path.Length > 0)
                    found.Add(new Found(reader.GetValue(1) as string ?? System.IO.Path.GetFileName(path), path));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error("Searching files through Windows Search failed", ex);
        }
        return found;
    }, cancel);

    /// <summary>The words searched for, without what the query language would read as syntax.</summary>
    internal static List<string> Words(string query) =>
        new string(query.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(6)
            .ToList();

    /// <summary>
    /// Every word as the start of a word in the name, among the user's own files (their folder, not
    /// its AppData), as Windows' Start finds them: not programs' files, mail or the web.
    /// </summary>
    internal static string Query(IReadOnlyList<string> words, int count, string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var terms = string.Join(" AND ", words.Select(w => $"\"{w}*\""));
        var scope = home.Replace('\\', '/').Replace("'", "''");
        var appData = home.TrimEnd('\\').Replace("'", "''") + @"\AppData\%";
        return $"SELECT TOP {count} System.ItemPathDisplay, System.ItemNameDisplay FROM SystemIndex " +
               $"WHERE SCOPE='file:{scope}' AND CONTAINS(System.FileName, '{terms}') AND NOT System.ItemPathDisplay LIKE '{appData}' " +
               "ORDER BY System.DateModified DESC";
    }
}
