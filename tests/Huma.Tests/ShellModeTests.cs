using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.32: HDE as the shell, in Explorer's place.</summary>
public class ShellModeTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" /min", "C:\\Program Files\\App\\app.exe", "/min")]
    [InlineData("C:\\Program Files\\App\\app.exe --tray", "C:\\Program Files\\App\\app.exe", "--tray")]
    [InlineData("C:\\Tools\\sync.EXE", "C:\\Tools\\sync.EXE", "")]
    [InlineData("rundll32.exe shell32.dll,Control_RunDLL", "rundll32.exe", "shell32.dll,Control_RunDLL")]
    [InlineData("  notepad  ", "notepad", "")]
    [InlineData("\"C:\\unclosed path", "C:\\unclosed path", "")]
    [InlineData("C:\\a.exefile\\b.cmd x", "C:\\a.exefile\\b.cmd", "x")]
    public void Run_key_commands_are_split_into_program_and_arguments(string command, string file, string arguments) =>
        Assert.Equal((file, arguments), StartupPrograms.Split(command));

    [Fact]
    public void Empty_commands_are_skipped() => Assert.Null(StartupPrograms.Split("   "));

    [Theory]
    [InlineData(new byte[] { 2, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 6, 0 }, true)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 7 }, false)]
    [InlineData(new byte[0], true)]
    public void Task_managers_startup_switch_is_read(byte[] state, bool enabled) => Assert.Equal(enabled, StartupPrograms.Enabled(state));

    [Theory]
    [InlineData("%SystemRoot%\\System32\\SndVolSSO.dll", true)]
    [InlineData("C:\\Windows\\System32\\stobject.dll", true)]
    [InlineData("\"C:\\Windows\\System32\\bthprops.cpl\"", true)]
    [InlineData("C:\\Windows\\System32\\PWSSO.DLL", true)]
    [InlineData("C:\\Windows\\System32\\shell32.dll", false)] // Explorer's own: not started
    [InlineData("C:\\Windows\\System32\\Windows.CloudStore.dll", false)]
    [InlineData(null, false)]
    public void Only_the_components_that_make_tray_icons_are_started(string? server, bool allowed) =>
        Assert.Equal(allowed, ShellServices.IsAllowed(server));

    [Fact]
    public void The_shell_value_is_hde_quoted_with_its_argument() =>
        Assert.Equal("\"C:\\Program Files\\HUMA\\Huma.exe\" --shell", ShellMode.Command("C:\\Program Files\\HUMA\\Huma.exe"));
}
