using System.IO;
using System.Text;
using Jardines.Native;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>`Jardines.exe --diag` writes what Jardines can see of the desktop to diag.txt (read-only).</summary>
internal static class Diagnostics
{
    public static void Run()
    {
        var sb = new StringBuilder();
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.SetLanguage(code);
                sb.AppendLine($"Language {code}: {Loc.Get("NewGarden")} | {Loc.Format("RulesApplied", 3)}");
            }
            Loc.SetLanguage(Loc.Automatic);
            sb.AppendLine($"Language auto ({Loc.Culture.Name}): {Loc.Get("NewGarden")}");

            var progman = DesktopShell.Progman;
            sb.AppendLine($"Progman: 0x{progman:X}");
            for (var c = FindWindowEx(progman, IntPtr.Zero, null, null); c != IntPtr.Zero; c = FindWindowEx(progman, c, null, null))
                sb.AppendLine($"  child 0x{c:X} {ClassOf(c)}");
            sb.AppendLine($"DefView: 0x{DesktopShell.FindDefView():X} parent {ClassOf(GetParent(DesktopShell.FindDefView()))}");
            sb.AppendLine($"ListView: 0x{DesktopShell.FindListView():X}");

            var icons = new DesktopIcons();
            sb.AppendLine($"Arrange flags: {icons.GetArrangeFlags()}");
            using var snap = icons.Snapshot();
            if (snap is null) sb.AppendLine("Snapshot: FAILED");
            else
            {
                sb.AppendLine($"Snapshot: {snap.Icons.Count} icons, spacing {snap.Spacing.X}x{snap.Spacing.Y}, origin {snap.Origin.X},{snap.Origin.Y}");
                foreach (var i in snap.Icons.Take(8)) sb.AppendLine($"  {i.Position.X},{i.Position.Y}  {Path.GetFileName(i.Name)}");
            }
            sb.AppendLine($"Desktop icon size: {icons.GetIconSize()}");
            sb.AppendLine(WallpaperBlur.Describe());

            // What a blurred garden would show in the middle of the primary monitor (saved as a picture).
            var display = DisplaySetup.Current();
            var work = display.Primary.Work;
            var cx = (work.Left + work.Right) / 2;
            var cy = (work.Top + work.Bottom) / 2;
            var area = new RECT { Left = cx - 240, Top = cy - 150, Right = cx + 240, Bottom = cy + 150 };
            using var wallpaper = new WallpaperBlur();
            using var bmp = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                LayeredPaint.FrostedPanel(g, area.Width, area.Height, area, wallpaper,
                    System.Drawing.Color.FromArgb(140, 0x20, 0x20, 0x20), 12);
            }
            var preview = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "diag-blur.png");
            bmp.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
            sb.AppendLine($"Blurred background preview: {preview}");
        }
        catch (Exception ex)
        {
            sb.AppendLine("ERROR " + ex);
        }
        Write(sb);
    }

    /// <summary>
    /// `Jardines.exe --diag-park`: checks that Explorer keeps an icon parked off screen (what roll-up
    /// and scrolling rely on). Moves one icon there for a moment and puts it back.
    /// </summary>
    public static void RunParkTest()
    {
        var sb = new StringBuilder();
        try
        {
            var icons = new DesktopIcons();
            using var before = icons.Snapshot();
            if (before is null || before.Icons.Count == 0)
            {
                sb.AppendLine("Park test: no desktop icons to test with.");
            }
            else
            {
                var icon = before.Icons[0];
                icons.Position(new[] { (icon.Pidl, IconParking.Point) });
                Thread.Sleep(700);
                using (var parked = icons.Snapshot())
                {
                    var now = parked?.ByName.GetValueOrDefault(icon.Name);
                    sb.AppendLine($"Park test: asked for {IconParking.Point.X},{IconParking.Point.Y}, got {now?.Position.X},{now?.Position.Y} " +
                                  $"=> {(now is { } p && IconParking.IsParked(p.Position, before.Spacing) ? "OK" : "FAILED")}");

                    // What the watchdog / exit would do with it (planned only, not applied).
                    if (parked is not null && now is not null)
                    {
                        var display = DisplaySetup.Current();
                        var anchor = new POINT(display.Primary.Work.Left + 16, display.Primary.Work.Top + 16);
                        var plan = IconParking.PlanRescue(parked, display, new[] { (now, anchor) }, Array.Empty<RECT>());
                        var target = plan.Count == 1 ? IconParking.Cell(parked, plan[0].At) : (RECT?)null;
                        var visible = target is { } t && display.Monitors.Any(m => FreeCells.Inside(t, m.Work));
                        sb.AppendLine($"Rescue plan: {(target is { } r ? $"{r.Left},{r.Top} (screen)" : "none")} => {(visible ? "OK" : "FAILED")}");
                    }
                }
                icons.Position(new[] { (icon.Pidl, icon.Position) });
                Thread.Sleep(300);
                using var after = icons.Snapshot();
                var back = after?.ByName.GetValueOrDefault(icon.Name)?.Position;
                sb.AppendLine($"Put back at {back?.X},{back?.Y} (was {icon.Position.X},{icon.Position.Y})");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("ERROR " + ex);
        }
        Write(sb);
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "diag.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString());
    }
}
