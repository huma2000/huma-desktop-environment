namespace Shell.Tests;

/// <summary>v0.36: HDE's own desktops: a wallpaper each, switching per screen, Caps Lock and the language switcher.</summary>
public class DesktopsPerScreenTests
{
    [Fact]
    public void A_desktops_picture_is_used_only_if_given_and_still_there()
    {
        var file = Path.GetTempFileName();
        try
        {
            var pictures = new List<string> { "", file, @"C:\gone\nothing.jpg" };
            Assert.Null(DesktopWallpapers.PictureOf(pictures, 0));
            Assert.Equal(file, DesktopWallpapers.PictureOf(pictures, 1));
            Assert.Null(DesktopWallpapers.PictureOf(pictures, 2));
            Assert.Null(DesktopWallpapers.PictureOf(pictures, 5));
            Assert.Null(DesktopWallpapers.PictureOf(pictures, -1));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Before_they_start_switching_per_screen_changes_nothing()
    {
        Assert.False(HdeDesktops.Running);
        HdeDesktops.PerScreen = true;
        Assert.Equal(0, HdeDesktops.Current);
        Assert.Equal(1, HdeDesktops.Count);
        HdeDesktops.PerScreen = false;
        Assert.Equal(0, HdeDesktops.Current);
    }

    [Fact]
    public void A_lock_key_counts_once_per_press_however_long_it_is_held()
    {
        var down = new HashSet<int>();
        Assert.Equal(LockKeys.VK_CAPITAL, LockKeys.Pressed(down, LockKeys.VK_CAPITAL, makes: true));
        Assert.Null(LockKeys.Pressed(down, LockKeys.VK_CAPITAL, makes: true)); // held: repeats
        Assert.Null(LockKeys.Pressed(down, LockKeys.VK_CAPITAL, makes: false));
        Assert.Equal(LockKeys.VK_CAPITAL, LockKeys.Pressed(down, LockKeys.VK_CAPITAL, makes: true));
        Assert.Equal(LockKeys.VK_NUMLOCK, LockKeys.Pressed(down, LockKeys.VK_NUMLOCK, makes: true));
        Assert.Null(LockKeys.Pressed(down, 0x41 /* A */, makes: true));
    }

    [Fact]
    public void Languages_are_named_in_their_own_language_numbered_when_shared()
    {
        Assert.Equal("English (United States)", LanguageSwitcher.LanguageName(0x0409));
        Assert.Equal("Español (España)", LanguageSwitcher.LanguageName(0x0C0A));
        var names = LanguageSwitcher.Name([new IntPtr(0x04090409), new IntPtr(0x0C0A0C0A), unchecked((nint)0xF0020409)]).Select(n => n.Name).ToList();
        Assert.Equal(["English (United States) (1)", "Español (España)", "English (United States) (2)"], names);
    }

    [Theory]
    [InlineData(0, 1, 3, 1)]
    [InlineData(2, 1, 3, 0)]
    [InlineData(0, -1, 3, 2)]
    public void The_switcher_goes_round(int from, int step, int count, int to) => Assert.Equal(to, LanguageSwitcher.Wrap(from + step, count));
}
