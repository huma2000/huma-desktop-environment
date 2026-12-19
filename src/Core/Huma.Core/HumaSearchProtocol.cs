using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Huma.Core;

// Shared with the Command Palette extension (src/Huma.CommandPalette links this
// file, so nothing here may need WPF): how it asks the running HUMA what it offers (commands,
// settings, docks, widgets, desktops…) and runs one. One request and one answer per connection,
// each a line of JSON, over a named pipe only this user can open. Garden items have their own pipe
// (Gardens' SearchProtocol), served only while the Gardens module is on; this one is HUMA's.

/// <summary>What the extension asks for.</summary>
public sealed class HumaRequest
{
    /// <summary>"hello" (is HUMA there: its process ID and words), "find" or "run".</summary>
    public string Op { get; set; } = "";
    /// <summary>The text typed (find); empty: everything.</summary>
    public string? Text { get; set; }
    /// <summary>Most results wanted (find).</summary>
    public int Max { get; set; } = 60;
    /// <summary>What to run (run): a result's <see cref="HumaItem.Id"/>.</summary>
    public string? Id { get; set; }
}

/// <summary>HUMA's answer.</summary>
public sealed class HumaResponse
{
    public bool Ok { get; set; }
    /// <summary>HUMA's process ID (hello), so the extension can let it come to the front.</summary>
    public int ProcessId { get; set; }
    /// <summary>The extension's words in HUMA's language (hello).</summary>
    public Dictionary<string, string>? Texts { get; set; }
    public List<HumaItem>? Items { get; set; }
}

/// <summary>One result.</summary>
public sealed class HumaItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Its kind's name and where it is ("Widget · Bottom dock").</summary>
    public string Subtitle { get; set; } = "";
    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Glyph { get; set; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HumaRequest))]
[JsonSerializable(typeof(HumaResponse))]
public sealed partial class HumaProtocolJson : JsonSerializerContext;

public static class HumaProtocol
{
    /// <summary>The pipe's name: one per user (pipe names are shared by every session on the PC).</summary>
    public static string PipeName => "Huma.Search." + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName) + PipeSuffix;

    /// <summary>For the tests: a pipe of their own, not the one of an HDE running meanwhile.</summary>
    internal static string PipeSuffix { get; set; } = "";

    /// <summary>Longest line read.</summary>
    public const int MaxLine = 1024 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancel)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, typeof(T), HumaProtocolJson.Default);
        var line = new byte[json.Length + 1];
        json.CopyTo(line, 0);
        line[^1] = (byte)'\n';
        await stream.WriteAsync(line, cancel);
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
        return JsonSerializer.Deserialize(buffer.ToArray(), typeof(T), HumaProtocolJson.Default) as T;
    }

    /// <summary>
    /// How long to wait for HUMA's pipe: it's there at once while HUMA runs. (Not checked beforehand
    /// with File.Exists: that opens the pipe, using up one of the server's waiting connections, so a
    /// question right after could find none free.)
    /// </summary>
    public static readonly TimeSpan ConnectWait = TimeSpan.FromMilliseconds(600);

    /// <summary>Asks the running HUMA (the extension's side). Null if it isn't running or didn't answer in time.</summary>
    public static async Task<HumaResponse?> AskAsync(HumaRequest request, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try
        {
            // CurrentUserOnly refuses a pipe another user made with this name first; Identification
            // stops whoever answers from acting as this user.
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(limit.Token))
            {
                connect.CancelAfter(ConnectWait);
                await pipe.ConnectAsync(connect.Token);
            }
            await WriteAsync(pipe, request, limit.Token);
            return await ReadAsync<HumaResponse>(pipe, limit.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or TimeoutException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
