using System.Diagnostics;
using System.Windows.Threading;
using Jardines.Native;

namespace Jardines.Services;

/// <summary>
/// Gives memory back to Windows after something big is done with (start-up, the settings or search
/// window closing): a full, compacting collection, then the pages Jardines no longer touches are
/// released. Jardines spends most of its time idle in the tray, so this keeps it small there.
/// </summary>
public static class MemoryTrim
{
    private static DispatcherTimer? _timer;

    /// <summary>Trims a few seconds from now (repeated calls just push it back).</summary>
    public static void Soon(TimeSpan delay)
    {
        _timer ??= new DispatcherTimer(DispatcherPriority.ApplicationIdle);
        _timer.Stop();
        _timer.Interval = delay;
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        _timer!.Stop();
        Now();
    }

    public static void Now()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var self = Process.GetCurrentProcess();
            NativeMethods.SetProcessWorkingSetSize(self.Handle, -1, -1);
        }
        catch (Exception ex)
        {
            Log.Error("Trimming memory failed", ex);
        }
    }
}
