using System.IO;
using System.Text;
using Jardines.Native;
using static Jardines.Native.NativeMethods;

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
        }
        catch (Exception ex)
        {
            sb.AppendLine("ERROR " + ex);
        }
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "diag.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString());
    }
}
