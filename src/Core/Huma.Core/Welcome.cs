using System.Windows;

namespace Huma.Core;

/// <summary>
/// A module's part of HDE's welcome (shown at the very first start): its pages, in order, between
/// the overview of HDE and the last page; what it does when the user finishes; and a line for the
/// last page saying what will happen.
/// </summary>
public sealed class WelcomePart
{
    public WelcomePart(IReadOnlyList<WelcomeStep> steps, Action finish)
    {
        Steps = steps;
        Finish = finish;
    }

    /// <summary>Its pages (none: only its line on the last page, if any).</summary>
    public IReadOnlyList<WelcomeStep> Steps { get; }

    /// <summary>The user finished the welcome: what was chosen on its pages is done now.</summary>
    public Action Finish { get; }

    /// <summary>The welcome was closed without finishing: what the module does then (nothing, by default).</summary>
    public Action? Skipped { get; init; }

    /// <summary>A line for the last page ("7 gardens will be made…"), asked each time it shows; null: none.</summary>
    public Func<string?>? Summary { get; init; }
}

/// <summary>One page of the welcome: its heading and its content, made again each time it shows (choices are kept by the module).</summary>
public sealed record WelcomeStep(string Heading, Func<UIElement> Page);
