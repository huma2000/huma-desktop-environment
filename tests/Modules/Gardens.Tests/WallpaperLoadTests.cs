using Gardens.Services;
using Drawing = System.Drawing;

namespace Gardens.Tests;

/// <summary>Blurred backgrounds decode the wallpaper straight to the small size they need.</summary>
public class WallpaperLoadTests
{
    private static string MakePicture(TempFolder temp, string name, int width, int height, Drawing.Imaging.ImageFormat format)
    {
        var path = Path.Combine(temp.Path, name);
        using var bmp = new Drawing.Bitmap(width, height);
        using (var g = Drawing.Graphics.FromImage(bmp)) g.Clear(Drawing.Color.SandyBrown);
        bmp.Save(path, format);
        return path;
    }

    [Theory]
    [InlineData("wall.bmp")]
    [InlineData("wall.png")]
    public void A_wallpaper_is_read_and_decoded_small(string name)
    {
        using var temp = new TempFolder();
        var format = name.EndsWith(".png") ? Drawing.Imaging.ImageFormat.Png : Drawing.Imaging.ImageFormat.Bmp;
        var path = MakePicture(temp, name, 1500, 1000, format);

        var size = WallpaperBlur.ReadSize(path);
        Assert.Equal(new Drawing.Size(1500, 1000), size);

        // Fitted on a 3000 px wide screen (2 screen px per picture px), rendered at 1/4: half the width is enough.
        var loaded = WallpaperBlur.Load(path, size!.Value, 2.0);
        Assert.NotNull(loaded);
        Assert.Equal(new Drawing.Size(1500, 1000), loaded!.Native);   // placement still uses the real size
        Assert.Equal(750, loaded.Image.Width);
        Assert.Equal(500, loaded.Image.Height);
        Assert.Equal(Drawing.Color.SandyBrown.ToArgb(), ((Drawing.Bitmap)loaded.Image).GetPixel(10, 10).ToArgb());
        loaded.Image.Dispose();
    }

    [Fact]
    public void Never_decoded_bigger_than_the_picture()
    {
        using var temp = new TempFolder();
        var path = MakePicture(temp, "small.png", 200, 100, Drawing.Imaging.ImageFormat.Png);
        var loaded = WallpaperBlur.Load(path, new Drawing.Size(200, 100), 50.0); // stretched huge
        Assert.Equal(200, loaded!.Image.Width);
        loaded.Image.Dispose();
    }

    [Fact]
    public void The_file_is_not_kept_open()
    {
        using var temp = new TempFolder();
        var path = MakePicture(temp, "wall.png", 400, 300, Drawing.Imaging.ImageFormat.Png);
        var loaded = WallpaperBlur.Load(path, WallpaperBlur.ReadSize(path)!.Value, 1.0);
        try
        {
            // While the picture is still in use: nobody else may hold the file (FileShare.None
            // fails if any handle is open; a delete could succeed with one open for sharing).
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }
        finally
        {
            loaded!.Image.Dispose();
        }
    }

    [Fact]
    public void Missing_or_broken_files_give_nothing()
    {
        using var temp = new TempFolder();
        Assert.Null(WallpaperBlur.ReadSize(Path.Combine(temp.Path, "missing.jpg")));
        var broken = temp.File("broken.jpg", 100);
        Assert.Null(WallpaperBlur.ReadSize(broken));
    }
}
