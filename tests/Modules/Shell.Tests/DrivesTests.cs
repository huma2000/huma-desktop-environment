using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>v0.34: drives plugged in without Explorer. Ejecting is never tried here: it would eject this PC's drives.</summary>
public class DrivesTests
{
    [Theory]
    [InlineData(0u, "")]
    [InlineData(1u, "A")]
    [InlineData(1u << 4, "E")]
    [InlineData((1u << 4) | (1u << 5) | (1u << 25), "EFZ")]
    public void The_broadcast_mask_gives_the_letters(uint units, string letters) =>
        Assert.Equal(letters, string.Concat(Drives.Letters(units)));

    [Theory]
    [InlineData(false, "MSOpenFolder", Drives.Choice.OpenFolder)]
    [InlineData(false, "MSTakeNoAction", Drives.Choice.Nothing)]
    [InlineData(false, "MSPromptEachTime", Drives.Choice.Ask)]
    [InlineData(false, null, Drives.Choice.Ask)]
    [InlineData(false, "SomeProgramHandler", Drives.Choice.Ask)] // another program's handler needs Explorer
    [InlineData(true, "MSOpenFolder", Drives.Choice.Nothing)]  // AutoPlay switched off
    public void AutoPlay_settings_are_followed(bool off, string? handler, Drives.Choice choice) =>
        Assert.Equal(choice, Drives.ChoiceFor(off, handler));
}
