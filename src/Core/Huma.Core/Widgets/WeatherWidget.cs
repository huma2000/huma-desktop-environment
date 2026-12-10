using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Huma.Core.Widgets;

/// <summary>A place found by name: what to show and where it is.</summary>
internal sealed record WeatherPlace(string Name, string Detail, double Latitude, double Longitude);

internal sealed record WeatherDay(DateOnly Date, int Code, double Max, double Min);

/// <summary>The weather now and the days ahead, in the units asked for.</summary>
internal sealed record WeatherReport(double Temperature, double FeelsLike, double Humidity, double Wind, int Code, bool Day, List<WeatherDay> Days);

/// <summary>
/// Open-Meteo, which needs no account or key. Nothing is asked until a place is chosen; then only
/// its position (rounded to about a kilometre) and the units go, every half hour at most, shared by
/// every widget showing the same place.
/// </summary>
internal static class WeatherService
{
    private static readonly HttpClient Http = MakeClient();
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30), Retry = TimeSpan.FromMinutes(5);

    private sealed class Slot
    {
        public WeatherReport? Report;
        public DateTime At, Tried;
        public bool Fetching, Failed;
    }

    private static readonly Dictionary<string, Slot> Slots = new();

    private static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20 }; // a forecast is a few kB
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HUMA-Desktop");
        return http;
    }

    internal static string PlacesUrl(string name, string language) =>
        "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(name.Trim()) + "&count=8&language=" + Uri.EscapeDataString(language) + "&format=json";

    internal static string ForecastUrl(double latitude, double longitude, bool fahrenheit) => FormattableString.Invariant(
        $"https://api.open-meteo.com/v1/forecast?latitude={Math.Round(latitude, 2)}&longitude={Math.Round(longitude, 2)}")
        + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5"
        + (fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");

    /// <summary>Places by that name, the likeliest first; null if the service couldn't be reached.</summary>
    public static async Task<List<WeatherPlace>?> FindAsync(string name, string language)
    {
        try
        {
            return ParsePlaces(await Http.GetStringAsync(PlacesUrl(name, language)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Log.Error("Places couldn't be looked up for the weather: " + ex.GetType().Name); // not the place: it's the user's
            return null;
        }
    }

    /// <summary>
    /// The last report for <paramref name="url"/>, fetching a new one (on the UI thread's terms) when
    /// it's half an hour old; <paramref name="fetched"/> is called when one arrives.
    /// </summary>
    public static (WeatherReport? Report, DateTime At, bool Failed) Look(string url, Action fetched)
    {
        if (!Slots.TryGetValue(url, out var slot)) Slots[url] = slot = new Slot();
        var now = DateTime.UtcNow;
        var stale = slot.Report is null || now - slot.At > Fresh;
        if (stale && !slot.Fetching && (!slot.Failed || now - slot.Tried > Retry)) Fetch(url, slot, fetched);
        return (slot.Report, slot.At, slot.Failed);
    }

    private static async void Fetch(string url, Slot slot, Action fetched)
    {
        slot.Fetching = true;
        slot.Tried = DateTime.UtcNow;
        try
        {
            slot.Report = ParseForecast(await Http.GetStringAsync(url));
            slot.At = DateTime.UtcNow;
            slot.Failed = false;
        }
        catch (Exception ex)
        {
            slot.Failed = true;
            Log.Error("The weather couldn't be fetched: " + ex.GetType().Name);
        }
        finally
        {
            slot.Fetching = false;
        }
        try
        {
            fetched();
        }
        catch (Exception ex)
        {
            Log.Error("A weather widget failed updating", ex);
        }
    }

    internal static List<WeatherPlace> ParsePlaces(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var places = new List<WeatherPlace>();
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return places;
        foreach (var r in results.EnumerateArray())
        {
            if (Text(r, "name") is not { Length: > 0 } name) continue;
            var detail = string.Join(", ", new[] { Text(r, "admin1"), Text(r, "country") }.Where(t => !string.IsNullOrEmpty(t) && t != name).Distinct());
            places.Add(new WeatherPlace(name, detail, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble()));
        }
        return places;
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static WeatherReport ParseForecast(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var times = daily.GetProperty("time");
        var codes = daily.GetProperty("weather_code");
        var highs = daily.GetProperty("temperature_2m_max");
        var lows = daily.GetProperty("temperature_2m_min");
        var days = new List<WeatherDay>();
        for (var i = 0; i < times.GetArrayLength(); i++)
        {
            // A day the service has no figures for yet is left out.
            if (codes[i].ValueKind != JsonValueKind.Number || highs[i].ValueKind != JsonValueKind.Number || lows[i].ValueKind != JsonValueKind.Number) continue;
            days.Add(new WeatherDay(DateOnly.ParseExact(times[i].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), codes[i].GetInt32(), highs[i].GetDouble(), lows[i].GetDouble()));
        }
        return new WeatherReport(
            current.GetProperty("temperature_2m").GetDouble(), current.GetProperty("apparent_temperature").GetDouble(),
            current.GetProperty("relative_humidity_2m").GetDouble(), current.GetProperty("wind_speed_10m").GetDouble(),
            current.GetProperty("weather_code").GetInt32(), current.GetProperty("is_day").GetInt32() == 1, days);
    }

    /// <summary>The words and the symbol for a WMO weather code.</summary>
    internal static (string Key, string Symbol) Condition(int code, bool day = true) => code switch
    {
        0 => ("WeatherClear", day ? "☀" : "\U0001F319"),
        1 => ("WeatherMostlyClear", day ? "☀" : "\U0001F319"),
        2 => ("WeatherPartlyCloudy", day ? "⛅" : "☁"),
        3 => ("WeatherCloudy", "☁"),
        45 or 48 => ("WeatherFog", "\U0001F32B"),
        >= 51 and <= 55 => ("WeatherDrizzle", "\U0001F326"),
        56 or 57 or 66 or 67 => ("WeatherFreezingRain", "\U0001F327"),
        >= 61 and <= 65 => ("WeatherRain", "\U0001F327"),
        (>= 71 and <= 77) or 85 or 86 => ("WeatherSnow", "\U0001F328"),
        >= 80 and <= 82 => ("WeatherShowers", "\U0001F326"),
        >= 95 and <= 99 => ("WeatherStorm", "⛈"),
        _ => ("WeatherCloudy", "☁"),
    };

    /// <summary>"12°", "-3°": whole degrees (never "-0°").</summary>
    internal static string Degrees(double value) => ((int)Math.Round(value, MidpointRounding.AwayFromZero)).ToString(CultureInfo.CurrentCulture) + "°";
}

/// <summary>
/// The weather where the user chooses: the temperature and the sky on the face, the next days in the
/// flyout. Opt-in: nothing is sent anywhere until a place is searched for and chosen.
/// </summary>
internal sealed class WeatherWidget : Widget
{
    private const string SymbolFont = "Segoe UI Symbol";
    private readonly TextBlock _symbol, _temperature;
    private readonly TextBlock? _place;
    private ContentControl? _body;
    private WeatherReport? _bodyShows;
    private bool _choosing;

    public WeatherWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        var big = look.Size >= 64;
        _symbol = FaceGlyph("⛅", big ? 0.4 : 0.5);
        _symbol.FontFamily = new FontFamily(SymbolFont);
        _temperature = FaceText(bold: true);
        _temperature.VerticalAlignment = VerticalAlignment.Center;
        if (big)
        {
            _temperature.FontSize = Math.Round(FaceFont * 1.3);
            _place = FaceText();
            _place.FontSize = Math.Round(FaceFont * 0.7);
            _place.Opacity = 0.8;
            _place.TextTrimming = TextTrimming.CharacterEllipsis;
            _place.MaxWidth = look.Size * 2;
            var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _symbol, _temperature } };
            _temperature.Margin = new Thickness(6, 0, 0, 0);
            SetFace(new StackPanel { Margin = new Thickness(6, 2, 6, 2), Children = { top, _place } });
        }
        else
        {
            var face = new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical, Margin = new Thickness(4, 0, 4, 0), Children = { _symbol, _temperature } };
            _temperature.Margin = look.Horizontal ? new Thickness(4, 0, 0, 0) : new Thickness(0);
            SetFace(face);
        }
    }

    private bool Chosen => Settings.Latitude is not null && Settings.Longitude is not null;

    private static bool Fahrenheit(WidgetSettings s) => s.Fahrenheit ?? !RegionInfo.CurrentRegion.IsMetric;

    private string Url => WeatherService.ForecastUrl(Settings.Latitude ?? 0, Settings.Longitude ?? 0, Fahrenheit(Settings));

    protected override bool FlyoutTakesKeyboard => !Chosen || _choosing;

    protected override void Update()
    {
        if (!Chosen)
        {
            _symbol.Text = "⛅";
            _symbol.Opacity = 0.6;
            _temperature.Visibility = Visibility.Collapsed;
            if (_place is not null) _place.Text = Loc.Get("WidgetWeatherChoose");
            ToolTip = Loc.Get("WidgetWeatherPick");
            return;
        }
        var (report, _, failed) = WeatherService.Look(Url, Update);
        if (_place is not null) _place.Text = Settings.Place ?? "";
        if (report is null)
        {
            _symbol.Text = "⛅";
            _symbol.Opacity = 0.6;
            _temperature.Visibility = Visibility.Collapsed;
            ToolTip = (Settings.Place is { } p ? p + ": " : "") + Loc.Get(failed ? "WidgetWeatherFailed" : "WidgetWeatherLoading");
        }
        else
        {
            var (key, symbol) = WeatherService.Condition(report.Code, report.Day);
            _symbol.Text = symbol;
            _symbol.Opacity = 1;
            _temperature.Text = WeatherService.Degrees(report.Temperature);
            _temperature.Visibility = Visibility.Visible;
            ToolTip = $"{Settings.Place}: {WeatherService.Degrees(report.Temperature)}, {Loc.Get(key)}";
        }
        // The flyout follows when a report arrives while it's open.
        if (_body is { IsLoaded: true } && !ReferenceEquals(report, _bodyShows)) _body.Content = Forecast();
    }

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Entry(Loc.Get("WidgetWeatherChoose"), Choose));
        if (!Chosen) return;
        menu.Items.Add(Check("WidgetWeatherFahrenheit", Fahrenheit(Settings), on =>
        {
            Settings.Fahrenheit = on;
            Changed();
        }));
        menu.Items.Add(Entry(Loc.Get("WidgetWeatherForget"), () =>
        {
            Settings.Place = null;
            Settings.Latitude = Settings.Longitude = null;
            Changed();
        }));
    }

    /// <summary>The flyout again, with the search (which takes the keyboard).</summary>
    private void Choose()
    {
        WidgetFlyout.CloseNow();
        _choosing = true;
        Dispatcher.BeginInvoke(Open, DispatcherPriority.Input);
    }

    protected override FrameworkElement Details()
    {
        var choosing = _choosing || !Chosen;
        _choosing = false;
        if (choosing) return Search();
        var panel = new StackPanel { Width = 300 };
        panel.Children.Add(Line(Settings.Place ?? Loc.Get("WidgetWeather"), 0.7));
        _body = new ContentControl { Content = Forecast() };
        panel.Children.Add(_body);
        panel.Children.Add(Link(Loc.Get("WidgetWeatherChoose"), Choose));
        var credit = Link(Loc.Get("WidgetWeatherCredit"), () => Open("https://open-meteo.com/"));
        credit.Margin = new Thickness(0, 6, 0, 0);
        credit.FontSize = Theme.FontSize - 1;
        panel.Children.Add(credit);
        return panel;
    }

    private FrameworkElement Forecast()
    {
        var (report, at, failed) = WeatherService.Look(Url, Update);
        _bodyShows = report;
        if (report is null)
        {
            var wait = Line(Loc.Get(failed ? "WidgetWeatherFailed" : "WidgetWeatherLoading"), 0.8);
            wait.TextWrapping = TextWrapping.Wrap;
            wait.Margin = new Thickness(0, 6, 0, 0);
            return wait;
        }
        var fahrenheit = Fahrenheit(Settings);
        var (key, symbol) = WeatherService.Condition(report.Code, report.Day);
        var panel = new StackPanel();
        var now = Big();
        now.Text = WeatherService.Degrees(report.Temperature);
        var sky = new TextBlock { Text = symbol, FontFamily = new FontFamily(SymbolFont), FontSize = Math.Round(Theme.FontSize * 2.6), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4),
            Children = { sky, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { now, Line(Loc.Get(key)) } } },
        });
        var wind = Math.Round(report.Wind).ToString(Formats) + (fahrenheit ? " mph" : " km/h");
        var more = Line(string.Join("  ·  ", Loc.Format("WidgetWeatherFeels", WeatherService.Degrees(report.FeelsLike)),
            Loc.Format("WidgetWeatherWind", wind), Loc.Format("WidgetWeatherHumidity", (report.Humidity / 100).ToString("P0", Formats))), 0.8);
        more.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(more);

        var days = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        days.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        days.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var today = DateOnly.FromDateTime(DateTime.Today);
        for (var i = 0; i < report.Days.Count; i++)
        {
            var d = report.Days[i];
            days.RowDefinitions.Add(new RowDefinition());
            var (dayKey, daySymbol) = WeatherService.Condition(d.Code);
            var name = new TextBlock { Text = i == 0 && d.Date <= today ? Loc.Get("WidgetToday") : Formats.TextInfo.ToTitleCase(d.Date.ToString("ddd", Formats)), Margin = new Thickness(0, 3, 12, 3), VerticalAlignment = VerticalAlignment.Center };
            var mark = new TextBlock { Text = daySymbol, FontFamily = new FontFamily(SymbolFont), FontSize = Theme.FontSize + 3, ToolTip = Loc.Get(dayKey), VerticalAlignment = VerticalAlignment.Center };
            var range = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            range.Inlines.Add(new System.Windows.Documents.Run(WeatherService.Degrees(d.Max)) { FontWeight = FontWeights.SemiBold });
            range.Inlines.Add(new System.Windows.Documents.Run("  " + WeatherService.Degrees(d.Min)) { Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 0x80, 0x80, 0x80)) });
            Grid.SetRow(name, i);
            Grid.SetRow(mark, i);
            Grid.SetColumn(mark, 1);
            Grid.SetRow(range, i);
            Grid.SetColumn(range, 2);
            days.Children.Add(name);
            days.Children.Add(mark);
            days.Children.Add(range);
        }
        panel.Children.Add(days);
        var asOf = Line(Loc.Format("WidgetWeatherUpdated", at.ToLocalTime().ToString("t", Formats)), 0.6);
        asOf.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(asOf);
        return panel;
    }

    /// <summary>The place search: what's sent said first, the box, then what was found.</summary>
    private FrameworkElement Search()
    {
        var panel = new StackPanel { Width = 320 };
        panel.Children.Add(Line(Loc.Get("WidgetWeather"), 0.7));
        var about = Line(Loc.Get("WidgetWeatherAbout"), 0.8);
        about.TextWrapping = TextWrapping.Wrap;
        about.Margin = new Thickness(0, 4, 0, 10);
        panel.Children.Add(about);
        panel.Children.Add(Line(Loc.Get("WidgetWeatherSearch")));
        var box = new TextBox { Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 4, 0, 0) };
        var find = new Button { Content = Loc.Get("WidgetWeatherFind"), Margin = new Thickness(6, 4, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        var row = new DockPanel();
        DockPanel.SetDock(find, Dock.Right);
        row.Children.Add(find);
        row.Children.Add(box);
        panel.Children.Add(row);
        var results = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(results);

        var asked = 0;
        async void Find()
        {
            var text = box.Text.Trim();
            if (text.Length < 2) return;
            var mine = ++asked;
            results.Children.Clear();
            results.Children.Add(Line(Loc.Get("WidgetWeatherSearching"), 0.7));
            var found = await WeatherService.FindAsync(text, Loc.Culture.TwoLetterISOLanguageName);
            if (mine != asked) return; // a newer search is on its way
            results.Children.Clear();
            if (found is null || found.Count == 0)
            {
                var none = Line(Loc.Get(found is null ? "WidgetWeatherFailed" : "WidgetWeatherNoPlaces"), 0.7);
                none.TextWrapping = TextWrapping.Wrap;
                results.Children.Add(none);
                return;
            }
            foreach (var place in found) results.Children.Add(PlaceRow(place));
        }
        find.Click += (_, _) => Find();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Find();
        };
        box.Loaded += (_, _) => box.Focus();
        return panel;
    }

    private Border PlaceRow(WeatherPlace place)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new System.Windows.Documents.Run(place.Name) { FontWeight = FontWeights.SemiBold });
        if (place.Detail.Length > 0) text.Inlines.Add(new System.Windows.Documents.Run("  " + place.Detail) { Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0x90, 0x90, 0x90)) });
        var row = Rounded(new Border { Padding = new Thickness(6, 4, 6, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = text });
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            WidgetFlyout.CloseNow();
            Settings.Place = place.Name;
            Settings.Latitude = place.Latitude;
            Settings.Longitude = place.Longitude;
            Changed();
        };
        return row;
    }
}
