using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Huma.Core.Answers;

/// <summary>
/// "100 usd to eur", "$20 in €", "50 euros a dólares": money from one currency to another, at the
/// European Central Bank's reference rates (published each working day, about 30 currencies against
/// the euro). The rates are fetched only when a currency conversion is typed, at most every 12
/// hours, and kept in HDE's folder; nothing about the search is sent (the address is fixed).
/// </summary>
public static partial class Currencies
{
    private const string Address = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(12), AfterFailure = TimeSpan.FromMinutes(30);

    private static Dictionary<string, double>? _rates; // currency → units per euro (EUR: 1)
    private static DateTime _day;
    private static DateTime _fetched, _failed;
    private static Task? _fetching;
    private static bool _readFile;

    /// <summary>New rates arrived (on a worker thread): a search shown again shows the conversion.</summary>
    public static event Action? Changed;

    /// <summary>The day the rates are of; null before any are known.</summary>
    public static DateTime? RatesDay => _rates is null ? null : _day;

    internal static string FilePath => Path.Combine(HumaPaths.DataFolder, "currency-rates.xml");

    /// <summary>For tests: these rates (units per euro), as of <paramref name="day"/>, and no fetching.</summary>
    internal static void Use(Dictionary<string, double>? rates, DateTime day)
    {
        _rates = rates is null ? null : new Dictionary<string, double>(rates, StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1 };
        _day = day;
        _fetched = rates is null ? default : DateTime.UtcNow;
        _readFile = true;
    }

    /// <summary>Symbols and names typed for a currency (its code works too).</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["€"] = "EUR", ["euro"] = "EUR", ["euros"] = "EUR",
        ["$"] = "USD", ["us$"] = "USD", ["dollar"] = "USD", ["dollars"] = "USD", ["dólar"] = "USD", ["dolar"] = "USD", ["dólares"] = "USD", ["dolares"] = "USD",
        ["£"] = "GBP", ["libra esterlina"] = "GBP", ["libras esterlinas"] = "GBP", ["sterling"] = "GBP",
        ["¥"] = "JPY", ["yen"] = "JPY", ["yenes"] = "JPY",
        ["₹"] = "INR", ["rupee"] = "INR", ["rupees"] = "INR",
        ["₩"] = "KRW", ["won"] = "KRW",
        ["fr"] = "CHF", ["franc"] = "CHF", ["francs"] = "CHF", ["franco suizo"] = "CHF", ["francos suizos"] = "CHF",
        ["zł"] = "PLN", ["zloty"] = "PLN", ["złoty"] = "PLN",
        ["r$"] = "BRL", ["real"] = "BRL", ["reales"] = "BRL",
        ["peso mexicano"] = "MXN", ["pesos mexicanos"] = "MXN", ["yuan"] = "CNY", ["renminbi"] = "CNY",
    };

    /// <summary>The currency a name stands for, if it's one HDE knows the code or a name of (its rate may still be missing).</summary>
    internal static string? Code(string name)
    {
        var n = name.Trim().TrimEnd('.');
        if (Names.TryGetValue(n, out var code)) return code;
        return CodePattern().IsMatch(n) ? n.ToUpperInvariant() : null;
    }

    [GeneratedRegex("^[A-Za-z]{3}$")]
    private static partial Regex CodePattern();

    /// <summary>"$20 in eur" taken apart: the amount and the two currencies' codes (null if it isn't put that way).</summary>
    internal static (double Amount, string From, string To)? Split(string text, CultureInfo culture)
    {
        var s = text.Trim();
        // A symbol before the number ("$20", "€ 5"): put after it, as "20 $".
        var symbol = SymbolFirst().Match(s);
        if (symbol.Success) s = symbol.Groups["n"].Value + " " + symbol.Groups["sym"].Value + symbol.Groups["rest"].Value;
        var match = Pattern().Match(s);
        if (!match.Success || !Conversions.TryNumber(match.Groups["n"].Value, culture, out var amount)) return null;
        if (Code(match.Groups["from"].Value) is not { } from || Code(match.Groups["to"].Value) is not { } to) return null;
        return (amount, from, to);
    }

    [GeneratedRegex(@"^(?<sym>[€$£¥₹₩]|r\$|us\$)\s*(?<n>\d[\d.,]*)(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SymbolFirst();

    [GeneratedRegex(@"^(?<n>\d[\d.,]*)\s*(?<from>[^\d\s].*?)\s+(?:to|in|into|as|en|a|->|→|=)\s+(?<to>[^\d].*?)\??$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    /// <summary>Whether the text asks for a currency conversion (whatever rates are known).</summary>
    public static bool Asked(string text, CultureInfo culture) => Split(text, culture) is { } s && s.From != s.To;

    /// <summary>
    /// The conversion asked for, at the rates known now; null if it isn't one or the rates aren't
    /// known (yet: asking starts fetching them, <see cref="Changed"/> says when they're there).
    /// </summary>
    public static (double Amount, string From, double Result, string To)? Convert(string text, CultureInfo culture, bool fetch = true)
    {
        if (Split(text, culture) is not { } asked || asked.From == asked.To) return null;
        if (fetch) Refresh();
        if (_rates is not { } rates || !rates.TryGetValue(asked.From, out var from) || !rates.TryGetValue(asked.To, out var to)) return null;
        return (asked.Amount, asked.From, asked.Amount / from * to, asked.To);
    }

    /// <summary>Reads the kept rates the first time; fetches new ones if they're old (once at a time).</summary>
    private static void Refresh()
    {
        if (!_readFile)
        {
            _readFile = true;
            try
            {
                if (File.Exists(FilePath) && Parse(File.ReadAllText(FilePath)) is { } kept)
                {
                    (_rates, _day) = kept;
                    _fetched = File.GetLastWriteTimeUtc(FilePath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("The kept currency rates couldn't be read", ex);
            }
        }
        var now = DateTime.UtcNow;
        if (_fetching is not null || now - _fetched < Fresh || now - _failed < AfterFailure) return;
        _fetching = Task.Run(Fetch);
    }

    private static async Task Fetch()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("HDE");
            var xml = await http.GetStringAsync(Address);
            if (Parse(xml) is not { } fetched) throw new FormatException("No rates in the answer");
            (_rates, _day) = fetched;
            _fetched = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(HumaPaths.DataFolder);
                File.WriteAllText(FilePath, xml);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("The currency rates couldn't be kept", ex);
            }
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            _failed = DateTime.UtcNow;
            Log.Error("Fetching the currency rates failed", ex);
        }
        finally
        {
            _fetching = null;
        }
    }

    /// <summary>The ECB's daily file: its day and each currency's rate (units per euro); null if it isn't one.</summary>
    internal static (Dictionary<string, double> Rates, DateTime Day)? Parse(string xml)
    {
        var day = DayPattern().Match(xml);
        var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1 };
        foreach (Match m in RatePattern().Matches(xml))
            if (double.TryParse(m.Groups["rate"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) && rate > 0)
                rates[m.Groups["code"].Value] = rate;
        if (!day.Success || rates.Count < 2 || !DateTime.TryParse(day.Groups["day"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        return (rates, date);
    }

    [GeneratedRegex(@"time=['""](?<day>\d{4}-\d{2}-\d{2})['""]")]
    private static partial Regex DayPattern();

    [GeneratedRegex(@"currency=['""](?<code>[A-Z]{3})['""]\s+rate=['""](?<rate>[\d.]+)['""]")]
    private static partial Regex RatePattern();
}
