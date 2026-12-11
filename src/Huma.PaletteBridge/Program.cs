using System.Text.Json;
using Huma.Core;

namespace Huma.PaletteBridge;

/// <summary>
/// Reads HUMA's requests from its input, a line each, and writes each answer to its output when
/// it's ready (answers can come in any order: each carries its request's number). Ends when HUMA
/// closes its input (HUMA ended), or after <see cref="IdleFor"/> without a request.
/// </summary>
public static class Program
{
    private static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(5);
    private static readonly object Out = new();
    private static long _lastRequest = Environment.TickCount64;

    [MTAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "--huma") return 1; // only HUMA starts it
        var extensions = new Extensions();
        var output = Console.OpenStandardOutput();
        using var input = new StreamReader(Console.OpenStandardInput());
        using var ended = new CancellationTokenSource();

        // Nobody asking for a while: the extensions (and the programs serving them) are let go.
        _ = Task.Run(async () =>
        {
            while (!ended.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30));
                if (Environment.TickCount64 - Interlocked.Read(ref _lastRequest) > IdleFor.TotalMilliseconds) Environment.Exit(0);
            }
        });

        while (input.ReadLine() is { } line)
        {
            Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
            BridgeRequest? request;
            try { request = JsonSerializer.Deserialize(line, BridgeProtocolJson.Default.BridgeRequest); }
            catch (JsonException) { continue; }
            if (request is null) continue;
            _ = Task.Run(() =>
            {
                BridgeResponse response;
                try { response = extensions.Answer(request); }
                catch (Exception ex)
                {
                    Extensions.Note($"Answering {request.Op} failed: {ex.Message}");
                    response = new BridgeResponse();
                }
                response.Seq = request.Seq;
                var json = JsonSerializer.SerializeToUtf8Bytes(response, BridgeProtocolJson.Default.BridgeResponse);
                lock (Out)
                {
                    output.Write(json);
                    output.WriteByte((byte)'\n');
                    output.Flush();
                }
            });
        }
        ended.Cancel();
        return 0;
    }
}
