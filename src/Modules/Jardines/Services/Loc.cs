using System.Globalization;
using System.Resources;

namespace Jardines.Services;

/// <summary>
/// User-visible text. Strings live in Resources/Strings.resx (English) and Strings.es.resx
/// (Spanish); add a language by adding Strings.&lt;code&gt;.resx and an entry in <see cref="Languages"/>.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("Jardines.Resources.Strings", typeof(Loc).Assembly);

    /// <summary>Languages offered in the menu: code + name in that language.</summary>
    public static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("es", "Español") };

    public const string Automatic = "auto";

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>"auto" follows the Windows display language.</summary>
    public static void SetLanguage(string? code)
    {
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

    public static string Get(string key) => Resources.GetString(key, Culture) ?? key;

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);
}
