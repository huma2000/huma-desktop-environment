namespace Huma.Tests;

/// <summary>v0.32: HDE as the shell, in Explorer's place (the host's part: making it the shell, loading the Shell module).</summary>
public class ShellModeTests
{
    [Fact]
    public void The_shell_value_is_hde_quoted_with_its_argument() =>
        Assert.Equal("\"C:\\Program Files\\HUMA\\Huma.exe\" --shell", ShellMode.Command("C:\\Program Files\\HUMA\\Huma.exe"));

    [Fact]
    public void The_shell_module_is_loaded_only_as_the_shell_and_never_offered_as_a_choice()
    {
        var shell = ModuleCatalog.Known.Single(e => e.Id == "shell");
        Assert.True(shell.AsShell);
        Assert.DoesNotContain(ModuleCatalog.Choosable, e => e.Id == "shell");
        Assert.Equal(ModuleCatalog.Known.Length - 1, ModuleCatalog.Choosable.Count());
    }

    /// <summary>The guard, with HDE ending with each of these codes in turn, half a minute apart.</summary>
    private static (int Runs, List<bool> GivenBack) Guarded(int[] codes, bool signingOut = false, bool elsewhere = false, int apart = 30)
    {
        var (runs, given, now) = (0, new List<bool>(), new DateTime(2026, 1, 1));
        ShellGuard.Follow(new ShellGuard.World(() => { now = now.AddSeconds(apart); return codes[runs++]; }, () => signingOut, () => elsewhere, given.Add, () => now, _ => { }));
        return (runs, given);
    }

    [Fact]
    public void A_crash_starts_hde_again_and_three_in_a_row_give_explorer_its_place_for_good()
    {
        var (runs, given) = Guarded([1, unchecked((int)0xE0434352), -1, 0]);
        Assert.Equal(3, runs);
        Assert.Equal([true], given);
        // Far apart they're no reason to give up.
        (runs, given) = Guarded([1, 1, 1, 1, 1, 0], apart: 90);
        Assert.Equal(6, runs);
        Assert.Equal([false], given);
    }

    [Fact]
    public void Restarting_keeps_hde_the_shell_and_closing_it_brings_explorer_for_the_session()
    {
        var (runs, given) = Guarded([ShellGuard.RestartCode, ShellGuard.RestartCode, ShellGuard.RestartCode, ShellGuard.RestartCode, 0]);
        Assert.Equal(5, runs);
        Assert.Equal([false], given);
        Assert.Empty(Guarded([0], elsewhere: true).GivenBack); // another HDE is there
    }

    [Fact]
    public void Signing_out_starts_nothing()
    {
        Assert.Empty(Guarded([0], signingOut: true).GivenBack);
        Assert.Equal(1, Guarded([1], signingOut: true).Runs);
        Assert.Empty(Guarded([0x40010004]).GivenBack);
    }
}
