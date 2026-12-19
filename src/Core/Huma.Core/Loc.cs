using System.Globalization;
using System.Resources;

namespace Huma.Core;

/// <summary>
/// User-visible text. Each module keeps its own strings (a Strings.resx in English, Strings.es.resx
/// in Spanish, and so on) and registers them with <see cref="AddStrings"/> when it loads; a key is
/// looked up in each registered source in turn. Add a language by adding Strings.&lt;code&gt;.resx to
/// every module and an entry in <see cref="Languages"/>.
/// </summary>
public static class Loc
{
    /// <summary>Swapped, never changed in place: read from several threads (search, hooks).</summary>
    private static volatile ResourceManager[] _sources = Array.Empty<ResourceManager>();
    private static readonly object Gate = new();

    /// <summary>Languages offered in the menu: code + name in that language.</summary>
    public static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("es", "Español") };

    public const string Automatic = "auto";

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>A module's strings (registering the same resources twice does nothing).</summary>
    public static void AddStrings(ResourceManager strings)
    {
        lock (Gate)
        {
            if (_sources.Any(s => s.BaseName == strings.BaseName)) return;
            _sources = _sources.Append(strings).ToArray();
        }
    }

    /// <summary>The language asked for last: a code, or "auto".</summary>
    public static string Chosen { get; private set; } = Automatic;

    /// <summary>"auto" follows the Windows display language.</summary>
    public static void SetLanguage(string? code)
    {
        Chosen = string.IsNullOrEmpty(code) ? Automatic : code;
        try
        {
            Culture = string.IsNullOrEmpty(code) || code == Automatic
                ? CultureInfo.CurrentUICulture
                : CultureInfo.GetCultureInfo(code);
        }
        catch (CultureNotFoundException)
        {
            Culture = CultureInfo.CurrentUICulture;
        }
    }

    /// <summary>The text for a key in the interface language; the key itself if no module has it.</summary>
    public static string Get(string key)
    {
        foreach (var source in _sources)
            if (source.GetString(key, Culture) is { } text) return text;
        return key;
    }

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);
}
