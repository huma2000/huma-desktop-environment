using System.IO;

namespace MagicStart.Services;

internal enum QuickLinkKind { Open, Terminal, TerminalAdmin, Explorer, Search, Run, Desktop, SignOut, Sleep, Hibernate, ShutDown, Restart, Menu }

/// <summary>An entry of the Win+X menu: its name's key (with its letter marked), what it does, and for a submenu its entries.</summary>
internal sealed record QuickLink(string Key, QuickLinkKind Kind, string? Target = null, IReadOnlyList<QuickLink>? Sub = null);

/// <summary>
/// What Windows 11's Win+X menu has, in its order: the system tools, the terminal, the everyday
/// entries, then shutting down and the desktop. Mobility Center (laptops only, and going away) is
/// left out.
/// </summary>
internal static class QuickLinks
{
    public static IReadOnlyList<IReadOnlyList<QuickLink>> Groups(bool canHibernate)
    {
        var power = new List<QuickLink> { new("StartQlSignOut", QuickLinkKind.SignOut), new("StartQlSleep", QuickLinkKind.Sleep) };
        if (canHibernate) power.Add(new("StartQlHibernate", QuickLinkKind.Hibernate));
        power.Add(new("StartQlShutDown", QuickLinkKind.ShutDown));
        power.Add(new("StartQlRestart", QuickLinkKind.Restart));
        return new[]
        {
            new QuickLink[]
            {
                new("StartQlApps", QuickLinkKind.Open, "ms-settings:appsfeatures"),
                new("StartQlPower", QuickLinkKind.Open, "ms-settings:powersleep"),
                new("StartQlEvents", QuickLinkKind.Open, "eventvwr.msc"),
                new("StartQlSystem", QuickLinkKind.Open, "ms-settings:about"),
                new("StartQlDevices", QuickLinkKind.Open, "devmgmt.msc"),
                new("StartQlNetwork", QuickLinkKind.Open, "ms-settings:network"),
                new("StartQlDisks", QuickLinkKind.Open, "diskmgmt.msc"),
                new("StartQlComputer", QuickLinkKind.Open, "compmgmt.msc"),
                new("StartQlTerminal", QuickLinkKind.Terminal),
                new("StartQlTerminalAdmin", QuickLinkKind.TerminalAdmin),
            },
            new QuickLink[]
            {
                new("StartQlTasks", QuickLinkKind.Open, "taskmgr.exe"),
                new("StartQlSettings", QuickLinkKind.Open, "ms-settings:"),
                new("StartQlFiles", QuickLinkKind.Explorer),
                new("StartQlSearch", QuickLinkKind.Search),
                new("StartQlRun", QuickLinkKind.Run),
            },
            new QuickLink[]
            {
                new("StartQlShutDownMenu", QuickLinkKind.Menu, Sub: power),
                new("StartQlDesktop", QuickLinkKind.Desktop),
            },
        };
    }

    /// <summary>Windows Terminal if it's installed (its "wt" alias), otherwise PowerShell.</summary>
    public static string Terminal()
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe");
        return File.Exists(wt) ? wt : Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    }

    /// <summary>Windows' Run dialog, as Win+R opens it (through the shell's automation object).</summary>
    public static void RunDialog()
    {
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
        var shell = Activator.CreateInstance(type);
        try
        {
            type.InvokeMember("FileRun", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
        }
        finally
        {
            if (shell is not null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }
}
