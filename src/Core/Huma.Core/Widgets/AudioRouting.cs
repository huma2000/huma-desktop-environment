using System.Runtime.InteropServices;

namespace Huma.Core.Widgets;

/// <summary>
/// Which device a program's sound goes to, as Windows' volume mixer page sets it (Settings → Sound →
/// Volume mixer): Windows keeps it for the program and moves what's playing. The class its settings
/// use isn't documented; where it's missing or changed, <see cref="Available"/> is false and nothing is offered.
/// </summary>
public static class AudioRouting
{
    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";
    private const string Before = @"\\?\SWD#MMDEVAPI#", After = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}"; // a playback device's interface
    private const int eRender = 0, eConsole = 0, eMultimedia = 1;

    // The places of the two calls in the class's table: after IInspectable's six, and nineteen others.
    private const int SetPlace = 25, GetPlace = 26;

    /// <summary>The same calls under the name Windows 11 (and 10 since 21H2) gives them, and the older one.</summary>
    private static readonly Guid[] Interfaces = { new("ab3d4648-e242-459f-b02f-541c70306324"), new("2a59116d-6c4f-45e0-a74f-707e3fef9258") };

    private static IntPtr _factory;
    private static bool _tried;

    public static bool Available => Factory() != IntPtr.Zero;

    /// <summary>The device the program was given; null: none, it follows the one in use.</summary>
    public static string? DeviceOf(int process)
    {
        var factory = Factory();
        if (factory == IntPtr.Zero) return null;
        if (Call<GetDevice>(factory, GetPlace)(factory, (uint)process, eRender, eMultimedia, out var text) != 0 || text == IntPtr.Zero) return null;
        try
        {
            return FromPath(Marshal.PtrToStringUni(WindowsGetStringRawBuffer(text, out _)));
        }
        finally
        {
            WindowsDeleteString(text);
        }
    }

    /// <summary>Its sound goes to the device from now on; null: to the one in use. False: Windows refused.</summary>
    public static bool Send(IEnumerable<int> processes, string? device)
    {
        var factory = Factory();
        if (factory == IntPtr.Zero) return false;
        var text = IntPtr.Zero;
        if (device is not null)
        {
            var path = ToPath(device);
            if (WindowsCreateString(path, path.Length, out text) != 0) return false;
        }
        try
        {
            var set = Call<SetDevice>(factory, SetPlace);
            var done = false;
            foreach (var process in processes)
                foreach (var role in new[] { eConsole, eMultimedia })
                {
                    var result = set(factory, (uint)process, eRender, role, text);
                    if (result == 0) done = true;
                    else Log.Error($"Sound: Windows didn't send a program to another device (0x{result:X8})");
                }
            return done;
        }
        finally
        {
            if (text != IntPtr.Zero) WindowsDeleteString(text);
        }
    }

    internal static string ToPath(string device) => Before + device + After;

    internal static string? FromPath(string? path) =>
        path is not null && path.StartsWith(Before, StringComparison.OrdinalIgnoreCase) && path.EndsWith(After, StringComparison.OrdinalIgnoreCase) && path.Length > Before.Length + After.Length
            ? path[Before.Length..^After.Length] : null;

    private static IntPtr Factory()
    {
        if (_tried) return _factory;
        _tried = true;
        try
        {
            if (WindowsCreateString(ClassName, ClassName.Length, out var name) != 0) return _factory;
            try
            {
                foreach (var candidate in Interfaces)
                {
                    var iid = candidate;
                    if (RoGetActivationFactory(name, ref iid, out var factory) != 0 || factory == IntPtr.Zero) continue;
                    _factory = factory; // kept while HDE runs
                    break;
                }
            }
            finally
            {
                WindowsDeleteString(name);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Error("Sound: programs can't be sent to another device on this Windows", ex);
        }
        return _factory;
    }

    private static T Call<T>(IntPtr factory, int place) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), place * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetDevice(IntPtr self, uint process, int flow, int role, IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDevice(IntPtr self, uint process, int flow, int role, out IntPtr device);

    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out IntPtr made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr text);
    [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr text, out uint length);
}
