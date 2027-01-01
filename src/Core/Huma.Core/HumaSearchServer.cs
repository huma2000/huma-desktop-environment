using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Threading;

namespace Huma.Core;

/// <summary>
/// Answers HUMA's page in the Command Palette (see <see cref="HumaProtocol"/>): what matches the text
/// typed (from <see cref="HumaSearch"/>), and running a result. Serves on worker threads; the search
/// and the running happen on the UI thread. The pipe only lets this user in. Started by the host,
/// whatever modules are on.
/// </summary>
public sealed class HumaSearchServer : IDisposable
{
    private const int MostResults = 200;
    private readonly Dispatcher _ui;
    private readonly Func<Dictionary<string, string>> _texts;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="texts">The extension's words in HUMA's language (asked on the UI thread).</param>
    public HumaSearchServer(Dispatcher ui, Func<Dictionary<string, string>> texts)
    {
        _ui = ui;
        _texts = texts;
    }

    public void Start()
    {
        for (var i = 0; i < 3; i++) _ = Task.Run(() => ServeAsync(_stop.Token)); // several, so one slow answer doesn't hold up the next keystroke
    }

    private static NamedPipeServerStream NewPipe()
    {
        var security = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(HumaProtocol.PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task ServeAsync(CancellationToken stop)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NewPipe();
                PipeCheck.MustOwn(pipe); // another user made the name first: not served (the wait grows below)
                await pipe.WaitForConnectionAsync(stop);
                if (!PipeCheck.ClientIsMe(pipe)) continue; // only this user's programs are answered
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                var request = await HumaProtocol.ReadAsync<HumaRequest>(pipe, limit.Token);
                var response = request is null ? new HumaResponse() : await AnswerAsync(request);
                await HumaProtocol.WriteAsync(pipe, response, limit.Token);
                failures = 0;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Don't spin or fill the log if the pipe can't be made: wait longer after each failure in a row.
                if (failures < 5) Log.Error("HUMA's search server failed", ex);
                var wait = TimeSpan.FromMilliseconds(Math.Min(500 << Math.Min(failures, 6), 30_000));
                failures++;
                try { await Task.Delay(wait, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task<HumaResponse> AnswerAsync(HumaRequest r)
    {
        switch (r.Op)
        {
            case "hello":
                return new HumaResponse { Ok = true, ProcessId = Environment.ProcessId, Texts = await _ui.InvokeAsync(_texts) };

            case "find":
            {
                var found = await _ui.InvokeAsync(() => HumaSearch.Find(r.Text ?? "", Math.Clamp(r.Max, 1, MostResults)).Select(ToItem).ToList());
                return new HumaResponse { Ok = true, Items = found };
            }

            case "run" when r.Id is { Length: > 0 } id:
            {
                // Not waited for: what it does may take a while (switching desktops) or open a dialog.
                var known = await _ui.InvokeAsync(() => HumaSearch.All().Any(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
                if (known)
                    _ = _ui.InvokeAsync(() =>
                    {
                        // Chosen in the palette, which was in front: what it opens (Start, the settings, a
                        // flyout) may come forward only if HUMA had the last input. An empty one of its own counts.
                        var input = new Native.NativeMethods.INPUT[1];
                        Native.NativeMethods.SendInput(1, input, System.Runtime.InteropServices.Marshal.SizeOf<Native.NativeMethods.INPUT>());
                        HumaSearch.Run(id);
                    });
                return new HumaResponse { Ok = known };
            }

            default:
                return new HumaResponse();
        }
    }

    /// <summary>A result as the extension shows it: its kind's name and where it is under its title.</summary>
    public static HumaItem ToItem(HumaFind f) => new()
    {
        Id = f.Id,
        Title = f.Title,
        Subtitle = f.Subtitle.Length > 0 ? HumaSearch.KindName(f.Kind) + "  ·  " + f.Subtitle : HumaSearch.KindName(f.Kind),
        Glyph = f.Glyph.Length > 0 ? f.Glyph : HumaSearch.KindGlyphs.GetValueOrDefault(f.Kind, ""),
    };

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
