using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MagicStart.Services;

/// <summary>The signed-in user, as Start shows them: their name and their account picture.</summary>
internal static class Account
{
    /// <summary>The user's full name if their account has one, otherwise their user name.</summary>
    public static string Name()
    {
        try
        {
            if (NetUserGetInfo(null, Environment.UserName, 10, out var buffer) == 0 && buffer != IntPtr.Zero)
            {
                try
                {
                    var info = Marshal.PtrToStructure<USER_INFO_10>(buffer);
                    if (!string.IsNullOrWhiteSpace(info.usri10_full_name)) return info.usri10_full_name;
                }
                finally
                {
                    NetApiBufferFree(buffer);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return Environment.UserName;
    }

    /// <summary>
    /// The account picture Windows shows, at about <paramref name="pixels"/> (the smallest one Windows
    /// keeps that's big enough); null if the user has none.
    /// </summary>
    public static ImageSource? Picture(int pixels)
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User?.Value is not { } sid) return null;
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
            if (key is null) return null;
            var sizes = key.GetValueNames()
                .Where(n => n.StartsWith("Image", StringComparison.Ordinal) && int.TryParse(n[5..], out _))
                .Select(n => (Size: int.Parse(n[5..]), Path: key.GetValue(n) as string))
                .Where(s => s.Path is not null && File.Exists(s.Path))
                .OrderBy(s => s.Size)
                .ToList();
            if (sizes.Count == 0) return null;
            var chosen = sizes.FirstOrDefault(s => s.Size >= pixels);
            var path = (chosen.Path ?? sizes[^1].Path)!;
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad; // the file isn't kept open
            image.DecodePixelWidth = pixels;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Error("Reading the account picture failed", ex);
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct USER_INFO_10
    {
        public string usri10_name, usri10_comment, usri10_usr_comment, usri10_full_name;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr buffer);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buffer);
}
