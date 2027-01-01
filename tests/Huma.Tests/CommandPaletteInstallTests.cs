using System.Security.AccessControl;
using System.Security.Principal;
using Huma.Core;
using Xunit;

namespace Huma.Tests;

/// <summary>How HDE's Command Palette extension gets installed.</summary>
public class CommandPaletteInstallTests
{
    [Theory]
    [InlineData(true, true, true, "Signed")] // a signed package always first
    [InlineData(false, true, true, "Files")] // developer mode, files that can be written next to
    [InlineData(false, true, false, "SignHere")] // installed in Program Files: signed here, not the files
    [InlineData(false, false, true, "Files")] // built from source, developer mode
    [InlineData(false, false, false, "None")]
    public void The_way_is_chosen_by_what_ships_and_where_it_can_be_registered(bool signed, bool unsigned, bool files, string way) =>
        Assert.Equal(way, CommandPalette.ChooseWay(signed, unsigned, files).ToString());

    [Fact]
    public void A_folder_only_others_can_write_in_isnt_one_to_register_from()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "huma-palette-" + Guid.NewGuid().ToString("N")));
        var me = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
        try
        {
            Assert.True(CommandPalette.CanWrite(folder.FullName));
            Assert.Empty(folder.GetFiles()); // the probe doesn't stay

            var security = folder.GetAccessControl();
            security.AddAccessRule(deny);
            folder.SetAccessControl(security);
            Assert.False(CommandPalette.CanWrite(folder.FullName));
        }
        finally
        {
            var security = folder.GetAccessControl();
            security.RemoveAccessRule(deny);
            folder.SetAccessControl(security);
            folder.Delete(recursive: true);
        }
    }
}
