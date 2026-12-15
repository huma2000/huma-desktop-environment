using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Huma.Core.Answers;

/// <summary>
/// "5 km to mi", "70 f en c", "2 gb in mib": a number, a unit, "to" (in, as, en, a, →, =) and
/// another unit of the same kind: length, mass, volume, temperature, area, speed, time and data.
/// Units by symbol or by name, in English or Spanish, singular or plural, accents or not.
/// </summary>
public static partial class Conversions
{
    public enum Kind { Length, Mass, Volume, Temperature, Area, Speed, Time, Data }

    /// <summary>A unit: its kind, how many of the kind's base unit it is (and, for temperatures, what's added), and how it's shown.</summary>
    public sealed record Unit(Kind Kind, double Factor, string Symbol, double Offset = 0);

    /// <summary>"5 km to mi" taken apart: the amount and the two unit names (null if it isn't put that way).</summary>
    internal static (double Amount, string From, string To)? Split(string text, CultureInfo culture)
    {
        var match = Pattern().Match(text.Trim());
        if (!match.Success || !TryNumber(match.Groups["n"].Value, culture, out var amount)) return null;
        return (amount, match.Groups["from"].Value.Trim(), match.Groups["to"].Value.Trim());
    }

    [GeneratedRegex(@"^(?<n>[-+]?\d[\d.,]*)\s*(?<from>[^\d\s].*?)\s+(?:to|in|into|as|en|a|->|→|=)\s+(?<to>[^\d].*?)\??$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>A number as typed: "." for decimals always, the language's decimal mark too; "1,000" groups in English.</summary>
    internal static bool TryNumber(string text, CultureInfo culture, out double value)
    {
        var mark = culture.NumberFormat.NumberDecimalSeparator;
        var s = text;
        if (mark == ",") s = s.Replace(',', '.');
        else s = GroupComma().Replace(s, "");
        return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    [GeneratedRegex(@",(?=\d{3}(\D|$))")]
    private static partial Regex GroupComma();

    /// <summary>The conversion asked for, worked out: the amount in the second unit (null if it isn't one).</summary>
    public static (double Amount, Unit From, double Result, Unit To)? Convert(string text, CultureInfo culture)
    {
        if (Split(text, culture) is not { } asked || Find(asked.From) is not { } from || Find(asked.To) is not { } to || from.Kind != to.Kind) return null;
        var inBase = asked.Amount * from.Factor + from.Offset;
        return (asked.Amount, from, (inBase - to.Offset) / to.Factor, to);
    }

    /// <summary>The unit with that name or symbol, if there is one.</summary>
    public static Unit? Find(string name)
    {
        var key = Key(name);
        if (Units.TryGetValue(key, out var unit)) return unit;
        // Plurals: "kilometers", "millas", "pulgadas", "galones".
        foreach (var ending in new[] { "es", "s" })
            if (key.Length > ending.Length + 1 && key.EndsWith(ending, StringComparison.Ordinal) && Units.TryGetValue(key[..^ending.Length], out unit)) return unit;
        return null;
    }

    /// <summary>A name as looked up: lower case (but "B" and "b" kept apart for bytes and bits is not needed: bits aren't offered), no accents, single spaces, no final dot.</summary>
    internal static string Key(string name)
    {
        var s = name.Trim().TrimEnd('.').Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder();
        foreach (var c in s)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        return string.Join(' ', plain.ToString().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Replace("º", "°").Replace("^2", "²").Replace("^3", "³");
    }

    private static readonly Dictionary<string, Unit> Units = Build();

    private static Dictionary<string, Unit> Build()
    {
        var units = new Dictionary<string, Unit>();
        void Add(Kind kind, double factor, string symbol, params string[] names) => Add2(kind, factor, 0, symbol, names);
        void Add2(Kind kind, double factor, double offset, string symbol, string[] names)
        {
            var unit = new Unit(kind, factor, symbol, offset);
            units[Key(symbol)] = unit;
            foreach (var name in names) units[Key(name)] = unit;
        }

        // Length, in metres.
        Add(Kind.Length, 1, "m", "meter", "metre", "metro");
        Add(Kind.Length, 1000, "km", "kilometer", "kilometre", "kilometro");
        Add(Kind.Length, 0.01, "cm", "centimeter", "centimetre", "centimetro");
        Add(Kind.Length, 0.001, "mm", "millimeter", "millimetre", "milimetro");
        Add(Kind.Length, 1e-6, "µm", "um", "micrometer", "micron", "micra");
        Add(Kind.Length, 1e-9, "nm", "nanometer", "nanometro");
        Add(Kind.Length, 1609.344, "mi", "mile", "milla");
        Add(Kind.Length, 0.9144, "yd", "yard", "yarda");
        Add(Kind.Length, 0.3048, "ft", "foot", "feet", "pie", "'");
        Add(Kind.Length, 0.0254, "in", "inch", "inches", "pulgada", "\"");
        Add(Kind.Length, 1852, "nmi", "nautical mile", "milla nautica");
        // Mass, in kilograms.
        Add(Kind.Mass, 1, "kg", "kilogram", "kilo", "kilogramo");
        Add(Kind.Mass, 0.001, "g", "gram", "gramme", "gramo");
        Add(Kind.Mass, 1e-6, "mg", "milligram", "miligramo");
        Add(Kind.Mass, 1000, "t", "tonne", "ton", "tonelada");
        Add(Kind.Mass, 0.45359237, "lb", "lbs", "pound", "libra");
        Add(Kind.Mass, 0.028349523125, "oz", "ounce", "onza");
        Add(Kind.Mass, 6.35029318, "st", "stone");
        // Volume, in litres.
        Add(Kind.Volume, 1, "l", "liter", "litre", "litro");
        Add(Kind.Volume, 0.001, "ml", "milliliter", "millilitre", "mililitro");
        Add(Kind.Volume, 0.01, "cl", "centiliter", "centilitre", "centilitro");
        Add(Kind.Volume, 0.1, "dl", "deciliter", "decilitre", "decilitro");
        Add(Kind.Volume, 1000, "m³", "m3", "cubic meter", "metro cubico");
        Add(Kind.Volume, 3.785411784, "gal", "gallon", "galon");
        Add(Kind.Volume, 0.946352946, "qt", "quart");
        Add(Kind.Volume, 0.473176473, "pt", "pint", "pinta");
        Add(Kind.Volume, 0.2365882365, "cup", "taza");
        Add(Kind.Volume, 0.0295735295625, "fl oz", "floz", "fluid ounce");
        Add(Kind.Volume, 0.01478676478125, "tbsp", "tablespoon", "cucharada");
        Add(Kind.Volume, 0.00492892159375, "tsp", "teaspoon", "cucharadita");
        // Temperature, in kelvins.
        Add2(Kind.Temperature, 1, 273.15, "°C", ["c", "celsius", "centigrade", "centigrado", "grados celsius"]);
        Add2(Kind.Temperature, 5.0 / 9, 273.15 - 32 * 5.0 / 9, "°F", ["f", "fahrenheit", "grados fahrenheit"]);
        Add(Kind.Temperature, 1, "K", "kelvin");
        // Area, in square metres.
        Add(Kind.Area, 1, "m²", "m2", "sq m", "square meter", "square metre", "metro cuadrado");
        Add(Kind.Area, 1e6, "km²", "km2", "sq km", "square kilometer", "square kilometre", "kilometro cuadrado");
        Add(Kind.Area, 1e-4, "cm²", "cm2", "square centimeter", "centimetro cuadrado");
        Add(Kind.Area, 1e4, "ha", "hectare", "hectarea");
        Add(Kind.Area, 4046.8564224, "ac", "acre");
        Add(Kind.Area, 0.09290304, "ft²", "ft2", "sq ft", "square foot", "square feet", "pie cuadrado");
        Add(Kind.Area, 2589988.110336, "mi²", "mi2", "sq mi", "square mile", "milla cuadrada");
        // Speed, in metres per second.
        Add(Kind.Speed, 1, "m/s", "mps");
        Add(Kind.Speed, 1 / 3.6, "km/h", "kmh", "kph", "kilometers per hour", "kilometros por hora");
        Add(Kind.Speed, 0.44704, "mph", "mi/h", "miles per hour", "millas por hora");
        Add(Kind.Speed, 1852 / 3600.0, "kn", "knot", "kt", "nudo");
        Add(Kind.Speed, 0.3048, "ft/s", "fps");
        // Time, in seconds.
        Add(Kind.Time, 0.001, "ms", "millisecond", "milisegundo");
        Add(Kind.Time, 1, "s", "sec", "second", "segundo");
        Add(Kind.Time, 60, "min", "minute", "minuto");
        Add(Kind.Time, 3600, "h", "hr", "hour", "hora");
        Add(Kind.Time, 86400, "d", "day", "dia");
        Add(Kind.Time, 604800, "wk", "week", "semana");
        Add(Kind.Time, 31557600, "yr", "year", "ano"); // a Julian year: 365.25 days
        // Data, in bytes: kB, MB… by thousands, KiB, MiB… by 1024s.
        Add(Kind.Data, 1, "B", "byte");
        Add(Kind.Data, 1e3, "kB", "kilobyte");
        Add(Kind.Data, 1e6, "MB", "megabyte");
        Add(Kind.Data, 1e9, "GB", "gigabyte");
        Add(Kind.Data, 1e12, "TB", "terabyte");
        Add(Kind.Data, 1024, "KiB", "kibibyte");
        Add(Kind.Data, 1048576, "MiB", "mebibyte");
        Add(Kind.Data, 1073741824, "GiB", "gibibyte");
        Add(Kind.Data, 1099511627776, "TiB", "tebibyte");
        return units;
    }

    /// <summary>An amount as shown: up to 6 significant digits, the language's separators.</summary>
    public static string Show(double value, CultureInfo culture)
    {
        if (value == 0) return "0";
        var magnitude = Math.Abs(value);
        if (magnitude >= 1e15 || magnitude < 1e-6) return value.ToString("G6", culture);
        var decimals = Math.Clamp(5 - (int)Math.Floor(Math.Log10(magnitude)), 0, 10);
        return Math.Round(value, decimals).ToString("#,0." + new string('#', Math.Max(decimals, 1)), culture);
    }
}
