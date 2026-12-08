using System.Windows.Threading;
using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// Gardens that show only sometimes (v0.19): on some virtual desktops, and/or on some days and
/// hours. A garden that shouldn't show is put away like a garden on another page (its icons are
/// parked) and comes back by itself.
/// </summary>
public sealed partial class GardenManager
{
    private VirtualDesktops.Watcher? _desktopsWatcher;
    private Guid? _virtualDesktop;
    private List<Guid> _virtualDesktopIds = new();
    private DispatcherTimer? _scheduleTimer;

    /// <summary>On the current page, and its days, hours and virtual desktops allow it now (quick-hide aside).</summary>
    private bool OnScreenNow(GardenModel f) => f.Page == Config.CurrentPage && AllowedNow(f);

    /// <summary>The garden's days, hours and virtual desktops allow it to show now.</summary>
    public bool AllowedNow(GardenModel f) =>
        (f.Schedule is not { } schedule || schedule.ShowsAt(DateTime.Now))
        && VirtualDesktops.Shows(f.VirtualDesktops, _virtualDesktop, _virtualDesktopIds);

    /// <summary>The virtual desktop in use (null if Windows doesn't say).</summary>
    public Guid? CurrentVirtualDesktop => _virtualDesktop;

    private void StartWhenWatching()
    {
        ReadVirtualDesktops();
        var ui = Dispatcher.CurrentDispatcher;
        _desktopsWatcher = new VirtualDesktops.Watcher(() => ui.InvokeAsync(OnVirtualDesktopsChanged));
        _scheduleTimer = new DispatcherTimer();
        _scheduleTimer.Tick += (_, _) =>
        {
            ScheduleNextCheck();
            if (Config.Gardens.Any(g => g.Schedule is not null)) RefreshShown();
        };
        ScheduleNextCheck();
        RefreshShown();
    }

    /// <summary>Times of day are whole minutes: look again just after the next minute starts.</summary>
    private void ScheduleNextCheck()
    {
        if (_scheduleTimer is null) return;
        var now = DateTime.Now;
        _scheduleTimer.Stop();
        _scheduleTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) + TimeSpan.FromMilliseconds(300 - Math.Min(now.Millisecond, 299));
        _scheduleTimer.Start();
    }

    private void StopWhenWatching()
    {
        _scheduleTimer?.Stop();
        _desktopsWatcher?.Dispose();
        _desktopsWatcher = null;
    }

    private void ReadVirtualDesktops()
    {
        _virtualDesktop = VirtualDesktops.Current();
        _virtualDesktopIds = VirtualDesktops.List().Select(d => d.Id).ToList();
    }

    private void OnVirtualDesktopsChanged()
    {
        if (_shuttingDown) return;
        var before = (_virtualDesktop, string.Join(",", _virtualDesktopIds));
        ReadVirtualDesktops();
        if (before == (_virtualDesktop, string.Join(",", _virtualDesktopIds))) return;
        RefreshShown();
    }

    /// <summary>Shows the gardens that may show now and puts away the ones that may not.</summary>
    public void RefreshShown()
    {
        if (_shuttingDown) return;
        var changed = false;
        foreach (var v in _views.Values)
        {
            var show = IsShownNow(v.Window.Model);
            if (show == v.Window.IsVisible) continue;
            if (show)
            {
                v.Window.Show();
                if (IsPeeking) v.Window.SetPeek(true);
            }
            else
            {
                if (IsPeeking) v.Window.SetPeek(false); // leaving the screen: no longer above other windows
                v.Window.Hide();
            }
            UpdateBackdrop(v);
            _layoutSoon.Add(v.Window.Model.Id); // its icons are parked, or come back
            changed = true;
        }
        if (!changed) return;
        PublishGardenRects();
        RequestPoll();
    }

    /// <summary>Sets when a garden shows (Settings → Gardens → When it shows).</summary>
    public void SetShowConditions(GardenModel f, List<Guid>? virtualDesktops, GardenSchedule? schedule)
    {
        f.VirtualDesktops = virtualDesktops is { Count: > 0 } ? virtualDesktops : null;
        f.Schedule = schedule;
        f.Normalize();
        RefreshShown();
        RequestSave();
    }
}
