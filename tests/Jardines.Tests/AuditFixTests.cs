using System.Windows.Input;
using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Behaviour added by the second optimization and security pass.</summary>
public class AuditFixTests
{
    // ------------------------------------------------------------ safe saves (Office renames the file away and back)

    [Theory]
    [InlineData(@"C:\Desk\~WRL0001.tmp", true)]   // Word
    [InlineData(@"C:\Desk\~$Budget.xlsx", true)]  // Office owner file
    [InlineData(@"C:\Desk\draft.TMP", true)]
    [InlineData(@"C:\Desk\save.temp", true)]
    [InlineData(@"C:\Desk\C5F43B10", true)]       // Excel: 8 hex digits, no extension
    [InlineData(@"C:\Desk\Budget.xlsx", false)]
    [InlineData(@"C:\Desk\Notes", false)]
    [InlineData(@"C:\Desk\ABCDEFGH", false)]      // 8 letters but not all hex
    [InlineData(@"C:\Desk\1234567", false)]       // 7 hex digits
    public void Temporary_names_are_recognised(string path, bool expected) =>
        Assert.Equal(expected, GardenManager.IsTemporaryName(path));

    [Fact]
    public void Hidden_files_count_as_temporary()
    {
        using var temp = new TempFolder();
        var path = temp.File("ordinary-name.docx");
        Assert.False(GardenManager.IsTemporaryName(path));
        File.SetAttributes(path, FileAttributes.Hidden);
        Assert.True(GardenManager.IsTemporaryName(path));
        File.SetAttributes(path, FileAttributes.Normal);
    }

    // ------------------------------------------------------------ global shortcuts read from the config

    [Theory]
    [InlineData("Peek", Gestures.Mods.Win | Gestures.Mods.Alt, Key.Space, true)]
    [InlineData("Peek", Gestures.Mods.Ctrl, Key.J, true)]
    [InlineData("Peek", Gestures.Mods.None, Key.F9, true)]     // function keys may stand alone
    [InlineData("Peek", Gestures.Mods.None, Key.A, false)]     // a plain letter would be taken from every app
    [InlineData("Peek", Gestures.Mods.Shift, Key.A, false)]    // Shift alone is typing
    [InlineData("Search", Gestures.Mods.None, Key.Escape, false)]
    [InlineData("EndPeek", Gestures.Mods.None, Key.Escape, true)] // only taken while peeking
    public void Global_shortcuts_need_ctrl_alt_or_win(string name, Gestures.Mods mods, Key key, bool allowed) =>
        Assert.Equal(allowed, Hotkeys.AllowedGlobally(name, mods, key));

    // ------------------------------------------------------------ rules

    [Fact]
    public void A_pathological_wildcard_is_no_match_not_an_exception()
    {
        var rule = new SortRule { NamePattern = string.Concat(Enumerable.Repeat("*a", 30)) + "b" };
        var facts = new RuleEngine.Facts(new string('a', 200) + ".txt", false, 1, DateTime.Now);
        var ex = Record.Exception(() => RuleEngine.Matches(rule, facts, DateTime.Now));
        Assert.Null(ex);
    }

    // ------------------------------------------------------------ config

    [Fact]
    public void The_restart_after_sign_out_flag_round_trips()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "config.json");
        var store = new ConfigStore();
        store.SaveTo(path, new AppConfig { RestartAfterSessionEnd = true });
        Assert.True(store.LoadFrom(path)!.RestartAfterSessionEnd);
    }
}
