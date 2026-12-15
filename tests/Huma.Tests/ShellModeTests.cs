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
}
