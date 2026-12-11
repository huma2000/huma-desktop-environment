using Huma.Core;
using Huma.Core.Native;
using Xunit;

namespace Huma.Tests;

public class TextMatchTests
{
    [Theory]
    [InlineData("Visual Studio Code", "visual", TextMatch.Start)]
    [InlineData("Visual Studio Code", "code", TextMatch.WordStart)]
    [InlineData("Barcode", "code", TextMatch.Inside)]
    [InlineData("Visual Studio Code", "vsc", TextMatch.Initials)]
    [InlineData("Visual Studio Code", "vscode", TextMatch.InOrder)]
    [InlineData("Google Chrome", "chrm", TextMatch.InOrder)]
    [InlineData("Google Chrome", "chorme", TextMatch.Typo)]
    [InlineData("Calculadora", "CÁLC", TextMatch.Start)]
    [InlineData("Paint", "pnit", TextMatch.None)]          // too short a word to be "one letter off" past its end
    [InlineData("Notepad", "zzz", TextMatch.None)]
    [InlineData("Notepad", "", TextMatch.None)]
    [InlineData("Settings", "sx", TextMatch.None)]            // two letters: only exact matches
    public void Names_match_closely_first_then_loosely(string name, string query, int expected) =>
        Assert.Equal(expected, TextMatch.Score(name, query));

    [Fact]
    public void Letters_in_order_must_start_a_word_and_stay_close()
    {
        // "ote" is inside "Notepad" (an exact part), but "npd" isn't: n…p…d from a word's start.
        Assert.Equal(TextMatch.InOrder, TextMatch.Score("Notepad", "npd"));
        // Scattered over a long name: no.
        Assert.Equal(TextMatch.None, TextMatch.Score("Microsoft Edge Update Service Helper", "mesh"));
    }

    [Theory]
    [InlineData(@"""C:\Windows\notepad.exe"",0", "notepad.exe")]
    [InlineData(@"C:\Windows\notepad.exe,0", "notepad.exe")]
    [InlineData(@"%windir%\notepad.exe", "notepad.exe")]
    public void A_program_is_read_from_a_registry_value(string value, string file) =>
        Assert.Equal(file, Path.GetFileName(InstalledApps.Exe(value)), ignoreCase: true);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Windows\System32\shell32.dll,4")]
    [InlineData(@"C:\nowhere\at\all.exe")]
    [InlineData(@"""C:\Program Files\Some\unins000.exe""")]
    public void What_isnt_an_existing_program_is_left_out(string? value) => Assert.Null(InstalledApps.Exe(value));

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.Paint_11.2502.161.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe", "Microsoft.Paint_8wekyb3d8bbwe")]
    [InlineData(@"C:\Program Files\Some\app.exe", null)]
    [InlineData(@"C:\Program Files\WindowsApps\odd.exe", null)]
    public void A_Store_apps_program_names_its_package(string exe, string? family) =>
        Assert.Equal(family, InstalledApps.PackageFamily(exe));

    [Theory]
    [InlineData("Mozilla Firefox (x64 en-US)", "Mozilla Firefox")]
    [InlineData("7-Zip 24.08 (x64)", "7-Zip")]
    [InlineData("Notepad++ v8.6.2", "Notepad++")]
    [InlineData("Paint", "Paint")]
    public void Names_are_compared_without_brackets_or_versions(string name, string plain) =>
        Assert.Equal(plain, InstalledApps.Plain(name));
}
