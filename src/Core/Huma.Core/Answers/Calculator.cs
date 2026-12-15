using System.Globalization;

namespace Huma.Core.Answers;

/// <summary>
/// Works out arithmetic typed into a search: + − × ÷ (also * x /), ^ powers, % percent, brackets,
/// √ and functions (sqrt, sin, cos, tan, asin, acos, atan in radians; ln, log, exp, abs, round,
/// floor, ceil), π and e, and multiplication left out ("2π", "3(4+1)"). A number alone is no sum.
/// The decimal point is "." always, and the language's own (",") too; "1,000" groups in English.
/// </summary>
public static class Calculator
{
    /// <summary>The value of <paramref name="text"/>; null if it isn't a sum (or has no finite value).</summary>
    public static double? Evaluate(string text, CultureInfo culture)
    {
        var s = text.Trim();
        if (s.StartsWith('=')) s = s[1..].TrimStart();
        if (s.Length == 0 || s.Length > 300) return null;
        try
        {
            var parser = new Parser(s, culture);
            var value = parser.Expression();
            parser.SkipSpaces();
            if (!parser.AtEnd || !parser.Worked) return null;
            return double.IsFinite(value) ? value : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>A result as shown: rounded off at 10 decimals, the language's separators.</summary>
    public static string Show(double value, CultureInfo culture)
    {
        var rounded = Math.Round(value, 10);
        var magnitude = Math.Abs(rounded);
        if (rounded != 0 && (magnitude >= 1e15 || magnitude < 1e-6)) return value.ToString("G12", culture);
        return rounded.ToString("#,0.##########", culture);
    }

    /// <summary>A result to copy: no group separators, so it pastes as a number.</summary>
    public static string Copy(double value, CultureInfo culture)
    {
        var rounded = Math.Round(value, 10);
        var magnitude = Math.Abs(rounded);
        if (rounded != 0 && (magnitude >= 1e15 || magnitude < 1e-6)) return value.ToString("G12", culture);
        return rounded.ToString("0.##########", culture);
    }

    private sealed class Parser
    {
        private readonly string _s;
        private readonly char _decimal;
        private int _i;

        public Parser(string s, CultureInfo culture)
        {
            _s = s;
            _decimal = culture.NumberFormat.NumberDecimalSeparator is [var c] ? c : '.';
        }

        /// <summary>Something beyond a plain number was worked out (an operator, a function, a constant).</summary>
        public bool Worked { get; private set; }

        public bool AtEnd => _i >= _s.Length;

        public void SkipSpaces()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }

        private char Peek()
        {
            SkipSpaces();
            return _i < _s.Length ? _s[_i] : '\0';
        }

        private bool Take(char c)
        {
            if (Peek() != c) return false;
            _i++;
            return true;
        }

        public double Expression()
        {
            var value = Term();
            while (true)
            {
                var c = Peek();
                if (c is '+') { _i++; value += Term(); }
                else if (c is '-' or '−' or '–') { _i++; value -= Term(); }
                else return value;
                Worked = true;
            }
        }

        private double Term()
        {
            var value = Unary();
            while (true)
            {
                var c = Peek();
                if (c is '*' or '×' or '·' || (c is 'x' or 'X' && !NextIsLetter(_i + 1))) { _i++; value *= Unary(); }
                else if (c is '/' or '÷' or ':') { _i++; value /= Unary(); }
                else if (c is '(' or 'π' or '√' || (char.IsLetter(c) && c is not ('x' or 'X'))) value *= Unary(); // left out: "2π", "3(4+1)"
                else return value;
                Worked = true;
            }
        }

        private bool NextIsLetter(int at) => at < _s.Length && char.IsLetter(_s[at]);

        private double Unary()
        {
            var c = Peek();
            if (c is '-' or '−' or '–')
            {
                _i++;
                return -Unary();
            }
            if (c == '+')
            {
                _i++;
                return Unary();
            }
            return Power();
        }

        private double Power()
        {
            var value = Postfix();
            if (Take('^'))
            {
                Worked = true;
                return Math.Pow(value, Unary()); // right to left: 2^3^2 = 2^9
            }
            return value;
        }

        private double Postfix()
        {
            var value = Primary();
            while (Take('%'))
            {
                Worked = true;
                value /= 100;
            }
            return value;
        }

        private double Primary()
        {
            var c = Peek();
            if (c == '(')
            {
                _i++;
                var inside = Expression();
                if (!Take(')')) throw new FormatException();
                return inside;
            }
            if (char.IsDigit(c) || c == '.' || c == _decimal) return Number();
            if (c == '√')
            {
                _i++;
                Worked = true;
                return Math.Sqrt(Postfix());
            }
            if (c == 'π')
            {
                _i++;
                Worked = true;
                return Math.PI;
            }
            if (char.IsLetter(c))
            {
                var start = _i;
                while (_i < _s.Length && char.IsLetter(_s[_i])) _i++;
                var name = _s[start.._i].ToLowerInvariant();
                Worked = true;
                if (name == "pi") return Math.PI;
                if (name == "e") return Math.E;
                Func<double, double>? f = name switch
                {
                    "sqrt" or "raiz" => Math.Sqrt, "sin" or "sen" => Math.Sin, "cos" => Math.Cos, "tan" => Math.Tan,
                    "asin" => Math.Asin, "acos" => Math.Acos, "atan" => Math.Atan, "ln" => Math.Log, "log" => Math.Log10,
                    "exp" => Math.Exp, "abs" => Math.Abs, "round" => v => Math.Round(v, MidpointRounding.AwayFromZero),
                    "floor" => Math.Floor, "ceil" => Math.Ceiling, _ => null,
                };
                if (f is null) throw new FormatException();
                if (Peek() != '(') throw new FormatException(); // functions take brackets: "sin(1)"
                return f(Primary());
            }
            throw new FormatException();
        }

        private double Number()
        {
            var digits = new System.Text.StringBuilder();
            var point = false;
            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (char.IsDigit(c)) digits.Append(c);
                else if ((c == '.' || c == _decimal) && !point)
                {
                    point = true;
                    digits.Append('.');
                }
                else if (c == ',' && _decimal != ',' && !point && Group(_i)) { /* "1,000": a group separator */ }
                else break;
                _i++;
            }
            if (digits.Length == 0 || digits.ToString() == ".") throw new FormatException();
            return double.Parse(digits.ToString(), CultureInfo.InvariantCulture);
        }

        /// <summary>A comma followed by exactly three digits.</summary>
        private bool Group(int at) =>
            _s.Length >= at + 4 && char.IsDigit(_s[at + 1]) && char.IsDigit(_s[at + 2]) && char.IsDigit(_s[at + 3])
            && (at + 4 >= _s.Length || !char.IsDigit(_s[at + 4]));
    }
}
