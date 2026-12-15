using System.Globalization;
using System.Text.RegularExpressions;

namespace Huma.Core.Answers;

/// <summary>An answer to what was typed: a sum's result, a conversion, a web address or a web search. Running it copies the result, or opens the page.</summary>
/// <param name="Kind">calculator, units, currency, address or web.</param>
public sealed record SearchAnswer(string Kind, string Title, string Subtitle, string Glyph, Action Run);

/// <summary>Which answers searches give, and the web search's engine (HDE's settings, huma.json).</summary>
public sealed class AnswerSettings
{
    public bool Calculator { get; set; } = true;
    public bool Units { get; set; } = true;
    /// <summary>Fetches the European Central Bank's rates when a conversion is typed.</summary>
    public bool Currency { get; set; } = true;
    /// <summary>A web search as the last result (and a web address typed: opening it).</summary>
    public bool Web { get; set; } = true;
    public WebEngine Engine { get; set; } = WebEngine.Bing;
    /// <summary>The address for <see cref="WebEngine.Custom"/>, with {0} where the words go.</summary>
    public string CustomAddress { get; set; } = "";
}

public enum WebEngine { Bing, Google, DuckDuckGo, Ecosia, Startpage, Custom }

/// <summary>
/// Answers in HDE's searches (Start's, the desktop's): sums, unit and currency conversions as you
/// type, and a web search as the last result (KRunner, Spotlight and GNOME's search have them).
/// Worked out here, on the UI thread, with nothing sent anywhere: only currency rates are fetched
/// (<see cref="Currencies"/>), and a web search opens the browser when chosen.
/// </summary>
public static partial class SearchAnswers
{
    /// <summary>What's on (the host sets it from its settings).</summary>
    public static AnswerSettings Settings { get; set; } = new();

    /// <summary>An answer may have changed with nothing typed (currency rates arrived): searches shown fill again.</summary>
    public static event Action? Changed;

    static SearchAnswers() => Currencies.Changed += () => Changed?.Invoke();

    /// <summary>The answers to <paramref name="query"/> at the top of a search's results: a sum, a conversion (none for most texts).</summary>
    public static IReadOnlyList<SearchAnswer> For(string query) => For(query, Loc.Culture, Settings);

    internal static IReadOnlyList<SearchAnswer> For(string query, CultureInfo culture, AnswerSettings settings, bool fetch = true)
    {
        var q = query.Trim();
        var answers = new List<SearchAnswer>();
        if (q.Length == 0 || DateLike().IsMatch(q)) return answers; // "15/12/2026" is a date, not a sum
        if (settings.Units && Conversions.Convert(q, culture) is { } unit)
        {
            var result = Conversions.Show(unit.Result, culture);
            answers.Add(new SearchAnswer("units", $"{Conversions.Show(unit.Amount, culture)} {unit.From.Symbol} = {result} {unit.To.Symbol}",
                Loc.Get("HumaAnswerUnits"), "", () => Copy(result.Replace(culture.NumberFormat.NumberGroupSeparator, ""))));
        }
        else if (settings.Currency && Currencies.Convert(q, culture, fetch) is { } money)
        {
            var result = money.Result.ToString("#,0.00", culture);
            var day = Currencies.RatesDay is { } d ? d.ToString("d", culture) : "";
            answers.Add(new SearchAnswer("currency", $"{money.Amount.ToString("#,0.##", culture)} {money.From} = {result} {money.To}",
                Loc.Format("HumaAnswerCurrency", day), "", () => Copy(money.Result.ToString("0.00", culture))));
        }
        else if (settings.Calculator && Calculator.Evaluate(q, culture) is { } value)
        {
            var shown = Calculator.Show(value, culture);
            answers.Add(new SearchAnswer("calculator", "= " + shown, Loc.Format("HumaAnswerCalculator", q.TrimStart('=').Trim()), "",
                () => Copy(Calculator.Copy(value, culture))));
        }
        return answers;
    }

    /// <summary>The last result: the web address typed, opened; otherwise the words searched for on the web. Null when off or nothing typed.</summary>
    public static SearchAnswer? Web(string query) => Web(query, Settings);

    internal static SearchAnswer? Web(string query, AnswerSettings settings)
    {
        var q = query.Trim();
        if (!settings.Web || q.Length == 0) return null;
        if (Address(q) is { } address)
            return new SearchAnswer("address", Loc.Format("HumaAnswerOpenAddress", address), Loc.Get("HumaAnswerWeb"), "", () => Launch.Open(address));
        if (SearchAddress(q, settings) is not { } url) return null;
        return new SearchAnswer("web", Loc.Format("HumaAnswerSearchWeb", q), EngineName(settings), "", () => Launch.Open(url));
    }

    /// <summary>A web address typed ("example.com/page", "https://…"), as a link to open; null if it isn't one.</summary>
    internal static string? Address(string text)
    {
        if (text.Contains(' ')) return null;
        if (Uri.TryCreate(text, UriKind.Absolute, out var full) && full.Scheme is "http" or "https" && full.Host.Contains('.')) return full.AbsoluteUri;
        var host = HostLike().Match(text);
        if (!host.Success) return null;
        // "notes.docx" is a file's name: a web address has "www.", a path, or a web ending.
        if (!text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && !host.Groups["path"].Success && !Endings.Contains(host.Groups["end"].Value)) return null;
        return Uri.TryCreate("https://" + text, UriKind.Absolute, out var guessed) ? guessed.AbsoluteUri : null;
    }

    [GeneratedRegex(@"^\d{1,4}[-/.]\d{1,2}[-/.]\d{1,4}$")]
    private static partial Regex DateLike();

    /// <summary>A host name with a known-looking ending (two letters or more, not a number), maybe a path: "example.com", "www.wikipedia.org/wiki/X".</summary>
    [GeneratedRegex(@"^(www\.)?[a-z0-9-]+(\.[a-z0-9-]+)*\.(?<end>[a-z]{2,})(:\d+)?(?<path>/\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex HostLike();

    private static readonly HashSet<string> Endings = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "org", "net", "edu", "gov", "int", "info", "biz", "io", "dev", "app", "ai", "co", "me", "tv", "xyz", "site", "online", "tech",
        "eu", "uk", "es", "de", "fr", "it", "nl", "be", "ch", "at", "se", "no", "fi", "dk", "pl", "pt", "ie", "gr", "cz", "ro", "hu",
        "us", "ca", "mx", "ar", "br", "cl", "pe", "au", "nz", "jp", "cn", "kr", "in", "ru", "ua", "tr", "za",
    };

    /// <summary>The engine's address with the words in it; null for a custom engine without a usable address.</summary>
    internal static string? SearchAddress(string words, AnswerSettings settings)
    {
        var pattern = settings.Engine switch
        {
            WebEngine.Google => "https://www.google.com/search?q={0}",
            WebEngine.DuckDuckGo => "https://duckduckgo.com/?q={0}",
            WebEngine.Ecosia => "https://www.ecosia.org/search?q={0}",
            WebEngine.Startpage => "https://www.startpage.com/do/search?q={0}",
            WebEngine.Custom => CustomValid(settings.CustomAddress) ? settings.CustomAddress.Trim() : null,
            _ => "https://www.bing.com/search?q={0}",
        };
        return pattern?.Replace("{0}", Uri.EscapeDataString(words));
    }

    /// <summary>A custom engine's address: http(s), with {0} for the words.</summary>
    public static bool CustomValid(string? address) =>
        address is { } a && a.Contains("{0}") && Uri.TryCreate(a.Trim().Replace("{0}", "x"), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    public static string EngineName(AnswerSettings settings) => settings.Engine switch
    {
        WebEngine.Custom => Uri.TryCreate(settings.CustomAddress.Trim().Replace("{0}", "x"), UriKind.Absolute, out var uri) ? uri.Host : "",
        WebEngine.DuckDuckGo => "DuckDuckGo",
        _ => settings.Engine.ToString(),
    };

    private static void Copy(string text)
    {
        try { System.Windows.Clipboard.SetText(text); }
        catch (Exception ex) { Log.Error("Copying an answer failed", ex); }
    }
}
