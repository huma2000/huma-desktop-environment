using System.Runtime.InteropServices;
using Gardens.Models;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;

namespace Gardens.Native;

/// <summary>
/// What's behind the gardens while peeking: a click-through window over each monitor, above the
/// other windows and below the gardens, that dims them or blurs them. Clicks go through it to the
/// windows (which ends the peek, as clicking outside the gardens does without it).
/// </summary>
internal static class PeekBackdrop
{
    private const string ClassName = "GardensPeekBackdrop";
    private static readonly WndProcDelegate Proc = DefWindowProc; // kept alive for the class
    private static bool _registered;
    private static readonly List<IntPtr> Windows = new();

    /// <summary>How dark the dimmed background is (0–255).</summary>
    private const byte DimAlpha = 0x80;

    /// <summary>Covers every monitor, before the gardens come up (they then go above it).</summary>
    public static void Show(PeekBackground kind, IEnumerable<MonitorInfo> monitors)
    {
        Hide();
        if (kind == PeekBackground.None) return;
        foreach (var m in monitors)
        {
            var hwnd = Create(kind);
            if (hwnd == IntPtr.Zero) continue;
            var b = m.Bounds;
            SetWindowPos(hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            Windows.Add(hwnd);
            DesktopLayer.AddPlain(hwnd); // docks go above it, as above the gardens
        }
    }

    public static void Hide()
    {
        foreach (var hwnd in Windows)
        {
            DesktopLayer.Remove(hwnd);
            DestroyWindow(hwnd);
        }
        Windows.Clear();
    }

    private static IntPtr Create(PeekBackground kind)
    {
        var hInstance = GetModuleHandle(null);
        if (!_registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = hInstance,
                hbrBackground = GetStockObject(BLACK_BRUSH),
                lpszClassName = ClassName,
            };
            _registered = RegisterClassEx(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410; // already registered
        }
        // Layered + transparent: the mouse goes through it. Never activated, not in Alt+Tab.
        var hwnd = CreateWindowEx((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST),
            ClassName, "", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            Log.Error($"Creating the peek background failed: {Marshal.GetLastWin32Error()}");
            return IntPtr.Zero;
        }

        if (kind == PeekBackground.Dim)
        {
            SetLayeredWindowAttributes(hwnd, 0, DimAlpha, LWA_ALPHA);
            return hwnd;
        }

        // Blur: the windows behind, frosted, with a light dark tint so the gardens stand out.
        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        var accent = new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND, GradientColor = 0x40000000 };
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            if (!SetWindowCompositionAttribute(hwnd, ref data))
            {
                // No blur on this system: dim instead rather than cover the screen in black.
                SetLayeredWindowAttributes(hwnd, 0, DimAlpha, LWA_ALPHA);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return hwnd;
    }

    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_BLURBEHIND = 3;
    private const int BLACK_BRUSH = 4;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const uint LWA_ALPHA = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int index);
}
