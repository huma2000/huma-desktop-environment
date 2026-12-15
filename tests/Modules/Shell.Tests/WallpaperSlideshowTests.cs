using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>v0.34: Windows' wallpaper slideshow without Explorer. The wallpaper itself is never changed here.</summary>
public class WallpaperSlideshowTests
{
    private static readonly string[] Three = [@"C:\p\a.jpg", @"C:\p\b.jpg", @"C:\p\c.jpg"];

    [Theory]
    [InlineData(null, @"C:\p\a.jpg")]
    [InlineData(@"C:\p\a.jpg", @"C:\p\b.jpg")]
    [InlineData(@"C:\P\B.JPG", @"C:\p\c.jpg")]
    [InlineData(@"C:\p\c.jpg", @"C:\p\a.jpg")]  // round again
    [InlineData(@"C:\other.jpg", @"C:\p\a.jpg")] // a picture not in the folder: from the start
    public void In_order_the_next_picture_follows(string? current, string next) =>
        Assert.Equal(next, WallpaperSlideshow.Next(Three, current, false, new Random(1)));

    [Fact]
    public void Shuffled_never_shows_the_same_picture_twice_in_a_row()
    {
        var chance = new Random(7);
        for (var i = 0; i < 50; i++) Assert.NotEqual(@"C:\p\b.jpg", WallpaperSlideshow.Next(Three, @"C:\p\b.jpg", true, chance));
    }

    [Fact]
    public void No_pictures_no_change() => Assert.Null(WallpaperSlideshow.Next([], null, false, new Random()));

    [Theory]
    [InlineData(null, 30)]
    [InlineData(0, 30)]
    [InlineData(600_000, 10)]
    [InlineData(1_000, 1)] // at least a minute
    public void The_interval_is_Windows_one(int? milliseconds, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), WallpaperSlideshow.IntervalOf(milliseconds));

    [Fact]
    public void The_folder_comes_from_slideshow_ini()
    {
        var (path, pidl) = WallpaperSlideshow.ParseIni(["[Slideshow]", "ImagesRootPIDL=AAAA", "ImagesRootPath = C:\\Pictures\\Walls"]);
        Assert.Equal(@"C:\Pictures\Walls", path);
        Assert.Equal("AAAA", pidl);
        Assert.Equal((null, null), WallpaperSlideshow.ParseIni(["[Slideshow]", "ImagesRootPath="]));
    }
}
