using System.Globalization;
using Huma.Core.Answers;

namespace Huma.Tests;

public class CalculatorTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Es = CultureInfo.GetCultureInfo("es-ES");

    [Theory]
    [InlineData("2+2", 4)]
    [InlineData("= 12*(3+4)", 84)]
    [InlineData("2^10", 1024)]
    [InlineData("2^3^2", 512)]
    [InlineData("-2^2", -4)]
    [InlineData("10/4", 2.5)]
    [InlineData("7 × 6", 42)]
    [InlineData("9 ÷ 3", 3)]
    [InlineData("3x4", 12)]
    [InlineData("80*15%", 12)]
    [InlineData("sqrt(16)+1", 5)]
    [InlineData("√9", 3)]
    [InlineData("2pi", 2 * Math.PI)]
    [InlineData("3(4+1)", 15)]
    [InlineData("log(1000)", 3)]
    [InlineData("1,000+1", 1001)]
    [InlineData("1.5*2", 3)]
    [InlineData("round(2.5)", 3)]
    public void Sums(string text, double value) => Assert.Equal(value, Calculator.Evaluate(text, En)!.Value, 9);

    [Fact]
    public void The_languages_decimal_comma() => Assert.Equal(3.75, Calculator.Evaluate("1,5*2,5", Es));

    [Theory]
    [InlineData("42")]
    [InlineData("(5)")]
    [InlineData("notepad")]
    [InlineData("1/0")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("foo(2)")]
    [InlineData("sin 2")]
    [InlineData("2 3")]
    [InlineData("")]
    public void Not_sums(string text) => Assert.Null(Calculator.Evaluate(text, En));

    [Fact]
    public void Shown_and_copied_in_the_language()
    {
        Assert.Equal("1,234,567.5", Calculator.Show(1234567.5, En));
        Assert.Equal("1.234.567,5", Calculator.Show(1234567.5, Es));
        Assert.Equal("1234567,5", Calculator.Copy(1234567.5, Es));
        Assert.Equal("0.3", Calculator.Show(0.1 + 0.2, En));
    }
}

public class ConversionsTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Es = CultureInfo.GetCultureInfo("es-ES");

    [Theory]
    [InlineData("5 km to mi", 3.10686)]
    [InlineData("10 in to cm", 25.4)]
    [InlineData("1 mile in feet", 5280)]
    [InlineData("100 c to f", 212)]
    [InlineData("32 °F in °C", 0)]
    [InlineData("0 k to c", -273.15)]
    [InlineData("1 kg to lb", 2.20462)]
    [InlineData("2 gb to mib", 1907.35)]
    [InlineData("1 gal to l", 3.78541)]
    [InlineData("90 min to h", 1.5)]
    [InlineData("100 km/h to mph", 62.1371)]
    [InlineData("1 ha to m2", 10000)]
    [InlineData("3 kilómetros a millas", 1.86411)]
    [InlineData("2 horas en minutos", 120)]
    public void Conversions_worked_out(string text, double result) =>
        Assert.Equal(result, Conversions.Convert(text, En)!.Value.Result, 2);

    [Fact]
    public void The_languages_decimal_comma() => Assert.Equal(2.5, Conversions.Convert("2,5 km a m", Es)!.Value.Result / 1000, 6);

    [Theory]
    [InlineData("5 km to kg")] // not the same kind
    [InlineData("5 km")]
    [InlineData("km to mi")]
    [InlineData("5 parsecs to m")]
    [InlineData("hello in there")]
    public void Not_conversions(string text) => Assert.Null(Conversions.Convert(text, En));

    [Fact]
    public void Shown_with_six_digits() => Assert.Equal("3.10686", Conversions.Show(3.106855961, En));
}

public sealed class CurrenciesTests : IDisposable
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public CurrenciesTests() => Currencies.Use(new() { ["USD"] = 1.25, ["GBP"] = 0.8, ["JPY"] = 160 }, new DateTime(2026, 12, 14));

    public void Dispose() => Currencies.Use(null, default);

    [Theory]
    [InlineData("100 eur to usd", 125)]
    [InlineData("125 usd in eur", 100)]
    [InlineData("$25 to £", 16)]
    [InlineData("10 dólares a euros", 8)]
    [InlineData("1 gbp to jpy", 200)]
    public void At_the_rates_known(string text, double result) => Assert.Equal(result, Currencies.Convert(text, En, fetch: false)!.Value.Result, 6);

    [Theory]
    [InlineData("100 eur to eur")]
    [InlineData("100 eur to xyz")]
    [InlineData("100 eur")]
    public void Not_conversions(string text) => Assert.Null(Currencies.Convert(text, En, fetch: false));

    [Fact]
    public void The_banks_file_is_read()
    {
        const string xml = """
            <gesmes:Envelope><Cube><Cube time='2026-12-14'>
            <Cube currency='USD' rate='1.0812'/><Cube currency='JPY' rate='162.5'/>
            </Cube></Cube></gesmes:Envelope>
            """;
        var (rates, day) = Currencies.Parse(xml)!.Value;
        Assert.Equal(new DateTime(2026, 12, 14), day);
        Assert.Equal(1.0812, rates["USD"]);
        Assert.Equal(1, rates["EUR"]);
        Assert.Null(Currencies.Parse("<html>not the file</html>"));
    }

    [Fact]
    public void Units_come_before_money_and_sums_last()
    {
        var all = new AnswerSettings();
        Assert.Equal("units", SearchAnswers.For("1 lb to kg", En, all, fetch: false).Single().Kind);
        Assert.Equal("currency", SearchAnswers.For("100 eur to usd", En, all, fetch: false).Single().Kind);
        Assert.Equal("calculator", SearchAnswers.For("2+2", En, all, fetch: false).Single().Kind);
        Assert.Empty(SearchAnswers.For("notepad", En, all, fetch: false));
        Assert.Empty(SearchAnswers.For("15/12/2026", En, all, fetch: false)); // a date
        Assert.Empty(SearchAnswers.For("2+2", En, new AnswerSettings { Calculator = false }, fetch: false));
    }
}

public class WebAnswerTests
{
    [Fact]
    public void The_words_searched_for_with_the_engine_chosen()
    {
        Assert.Equal("https://www.bing.com/search?q=hello%20world", SearchAnswers.SearchAddress("hello world", new AnswerSettings()));
        Assert.Equal("https://duckduckgo.com/?q=a%26b", SearchAnswers.SearchAddress("a&b", new AnswerSettings { Engine = WebEngine.DuckDuckGo }));
        var custom = new AnswerSettings { Engine = WebEngine.Custom, CustomAddress = "https://search.example/?s={0}" };
        Assert.Equal("https://search.example/?s=x", SearchAnswers.SearchAddress("x", custom));
        Assert.Equal("search.example", SearchAnswers.EngineName(custom));
        Assert.Null(SearchAnswers.SearchAddress("x", new AnswerSettings { Engine = WebEngine.Custom, CustomAddress = "file:///c:/{0}" }));
        Assert.Null(SearchAnswers.Web("x", new AnswerSettings { Web = false }));
        Assert.Null(SearchAnswers.Web("  ", new AnswerSettings()));
    }

    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("www.wikipedia.org/wiki/HDE", "https://www.wikipedia.org/wiki/HDE")]
    [InlineData("http://intranet.local/x", "http://intranet.local/x")]
    [InlineData("notepad", null)]
    [InlineData("readme.txt x", null)]
    [InlineData("notes.docx", null)]
    [InlineData("example.dev", "https://example.dev/")]
    [InlineData("3.14", null)]
    public void Web_addresses_typed(string text, string? address) => Assert.Equal(address, SearchAnswers.Address(text));

    [Fact]
    public void An_address_is_opened_rather_than_searched_for() =>
        Assert.Equal("address", SearchAnswers.Web("example.com", new AnswerSettings())!.Kind);
}
