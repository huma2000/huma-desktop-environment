using System.Globalization;
using System.Text;

namespace Huma.Core;

/// <summary>
/// How well a name matches what's typed, the same in every HUMA search (Start's apps, HUMA's
/// actions, Windows' settings): case and accents never matter, and a typo or a missing letter
/// still finds it, after the exact matches.
/// </summary>
public static class TextMatch
{
    public const int Start = 0, WordStart = 1, Inside = 2, Initials = 3, InOrder = 4, Typo = 5, None = -1;

    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    private static readonly char[] Breaks = { ' ', '-', '_', '.', '(', ')', '[', ']', '&', '+', ',', '/', '\\', ':' };

    /// <summary>
    /// <see cref="Start"/>: the name starts with it; <see cref="WordStart"/>: a word of it does;
    /// <see cref="Inside"/>: it's inside; <see cref="Initials"/>: the words' initials start with
    /// it ("vsc": Visual Studio Code); <see cref="InOrder"/>: its letters are there in order, from
    /// the start of a word and not far apart ("vscode", "chrm"); <see cref="Typo"/>: a word starts
    /// with it but for one letter wrong, missing, extra or swapped ("chorme": Chrome). Lower is
    /// better; <see cref="None"/>: no match.
    /// </summary>
    public static int Score(string? name, string? query)
    {
        query = query?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(query)) return None;
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        if (compare.IsPrefix(name, query, Loose)) return Start;
        var words = name.Split(Breaks, StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words)
            if (compare.IsPrefix(w, query, Loose)) return WordStart;
        if (compare.IndexOf(name, query, Loose) >= 0) return Inside;
        if (query.Length > 1 && words.Length > 0 && compare.IsPrefix(string.Concat(words.Select(w => w[0])), query, Loose)) return Initials;
        if (query.Length < 3) return None;
        var folded = Fold(name);
        var typed = Fold(query).Replace(" ", "");
        if (typed.Length >= 3 && InOrderFromWord(folded, typed)) return InOrder;
        if (typed.Length >= 4)
            foreach (var w in folded.Split(Breaks, StringSplitOptions.RemoveEmptyEntries))
                if (OneEditFromStart(w, typed)) return Typo;
        return None;
    }

    /// <summary>Lower case, without accents ("Cálculo" → "calculo").</summary>
    internal static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }

    /// <summary>Every letter typed found in order, starting at a word's start, within four times as many letters.</summary>
    private static bool InOrderFromWord(string name, string typed)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] != typed[0] || (i > 0 && char.IsLetterOrDigit(name[i - 1]))) continue;
            var j = 1;
            var k = i + 1;
            var end = Math.Min(name.Length, i + typed.Length * 4);
            while (k < end && j < typed.Length)
            {
                if (name[k] == typed[j]) j++;
                k++;
            }
            if (j == typed.Length) return true;
        }
        return false;
    }

    /// <summary>
    /// The word's start (as long as what's typed, give or take a letter) is what's typed with one
    /// letter wrong, missing, extra, or two side by side swapped.
    /// </summary>
    private static bool OneEditFromStart(string word, string typed)
    {
        for (var length = typed.Length - 1; length <= typed.Length + 1; length++)
        {
            if (length < 3 || length > word.Length) continue;
            if (Distance(word.AsSpan(0, length), typed) <= 1) return true;
        }
        return false;
    }

    /// <summary>Edits from one to the other (a letter changed, added, taken away, or two swapped), stopping past 1.</summary>
    private static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return 2;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
            }
        }
        return d[a.Length, b.Length];
    }
}
