using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jardines.Services;

// Shared with the Command Palette extension (src/Jardines.CommandPalette links this file): how it
// asks the running Jardines for search results and hands it what to do with one. One request and one
// answer per connection, each a line of JSON, over a named pipe only this user can open.

/// <summary>What the extension asks for.</summary>
public sealed class SearchRequest
{
    /// <summary>"hello" (is Jardines there; its process ID), "search", "opened", "reveal" or "quicklook".</summary>
    public string Op { get; set; } = "";
    /// <summary>The text typed (search).</summary>
    public string? Text { get; set; }
    /// <summary>Most results wanted (search).</summary>
    public int Max { get; set; } = 40;
    /// <summary>The item (opened, reveal, quicklook).</summary>
    public string? Path { get; set; }
    /// <summary>The garden and tab it was found in (reveal).</summary>
    public string? Garden { get; set; }
    public int Tab { get; set; }
    /// <summary>The results shown, for the quick look's arrow keys (quicklook).</summary>
    public List<string>? Paths { get; set; }
}

/// <summary>Jardines' answer.</summary>
public sealed class SearchResponse
{
    public bool Ok { get; set; }
    /// <summary>Jardines' process ID (hello), so the extension can let it come to the front.</summary>
    public int ProcessId { get; set; }
    /// <summary>The words for "Search your gardens" and so on, in Jardines' language (hello).</summary>
    public Dictionary<string, string>? Texts { get; set; }
    public List<SearchHit>? Results { get; set; }
}

/// <summary>One result: what it is and where it is.</summary>
public sealed class SearchHit
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>"Garden › Tab · Page".</summary>
    public string Where { get; set; } = "";
    public string Garden { get; set; } = "";
    public int Tab { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SearchRequest))]
[JsonSerializable(typeof(SearchResponse))]
public sealed partial class SearchProtocolJson : JsonSerializerContext;

public static class SearchProtocol
{
    /// <summary>The pipe's name: one per user (pipe names are shared by every session on the PC).</summary>
    public static string PipeName =>
        "Jardines.Search." + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    /// <summary>Longest line read (a quick look's list of paths is the biggest thing sent).</summary>
    public const int MaxLine = 4 * 1024 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancel)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, typeof(T), SearchProtocolJson.Default);
        await stream.WriteAsync(json, cancel);
        await stream.WriteAsync("\n"u8.ToArray(), cancel);
        await stream.FlushAsync(cancel);
    }

    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken cancel) where T : class
    {
        var buffer = new MemoryStream();
        var one = new byte[4096];
        while (buffer.Length < MaxLine)
        {
            var n = await stream.ReadAsync(one, cancel);
            if (n <= 0) break;
            var end = Array.IndexOf(one, (byte)'\n', 0, n);
            buffer.Write(one, 0, end >= 0 ? end : n);
            if (end >= 0) break;
        }
        if (buffer.Length == 0) return null;
        return JsonSerializer.Deserialize(buffer.ToArray(), typeof(T), SearchProtocolJson.Default) as T;
    }

    /// <summary>Asks the running Jardines (the extension's side). Null if it isn't running or didn't answer in time.</summary>
    public static async Task<SearchResponse?> AskAsync(SearchRequest request, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);
            await WriteAsync(pipe, request, limit.Token);
            return await ReadAsync<SearchResponse>(pipe, limit.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or TimeoutException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
