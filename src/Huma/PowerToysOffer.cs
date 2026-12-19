using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Huma;

/// <summary>
/// The welcome's offer to install Microsoft PowerToys, for those who want to use it with HDE: a
/// button (winget in its own window, or the Microsoft Store) and how it's going. Shown only where
/// PowerToys isn't installed; nothing is installed unless the button is pressed.
/// </summary>
internal sealed class PowerToysOffer : StackPanel
{
    private readonly Func<Version?> _installed;
    private readonly Func<Task<bool>> _install;
    private readonly TextBlock _status = WelcomeKit.Hint("");
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _busy;

    public PowerToysOffer(Func<Version?>? installed = null, Func<Task<bool>>? install = null)
    {
        _installed = installed ?? PowerToys.InstalledVersion;
        _install = install ?? PowerToys.InstallAsync;
        Button = new Button { Content = Loc.Get("PtInstall"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 6, 0, 4) };
        Button.Click += async (_, _) => await InstallAsync();
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite); // read aloud as it changes
        Children.Add(Button);
        Children.Add(_status);
        // The Store gives no word when it's done: looked at now and then while the page shows.
        _look.Tick += (_, _) => { if (!_busy) Refresh(); };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_busy) Refresh();
            _look.IsEnabled = IsVisible;
        };
        Unloaded += (_, _) => _look.Stop();
        Refresh();
    }

    internal Button Button { get; }
    internal string Status => _status.Text;

    private void Refresh()
    {
        if (_installed() is not { } version) return; // what was said last stays
        _status.Text = Loc.Format("PtStatusInstalled", version.ToString(3));
        Button.Visibility = Visibility.Collapsed;
    }

    internal async Task InstallAsync()
    {
        _busy = true;
        Button.IsEnabled = false;
        var store = PowerToys.WingetExe() is null;
        _status.Text = Loc.Get(store ? "PtInstallStore" : "PtInstalling");
        var worked = await _install();
        _busy = false;
        Button.IsEnabled = true;
        if (!worked && !store) _status.Text = Loc.Get("PtInstallFailed");
        Refresh();
    }
}
