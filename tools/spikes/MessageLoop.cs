using System.Runtime.InteropServices;

namespace Huma.Spikes;

/// <summary>Runs this thread's window messages until Enter is pressed in the console.</summary>
internal static class MessageLoop
{
    private const uint WM_QUIT = 0x12;

    public static void RunUntilEnter()
    {
        var thread = GetCurrentThreadId();
        new Thread(() =>
        {
            Console.ReadLine();
            PostThreadMessage(thread, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }) { IsBackground = true }.Start();
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
}
