using System.Runtime.InteropServices;

namespace Huma.Core.Native;

/// <summary>
/// Windows' notification listener (<c>Windows.UI.Notifications.Management.UserNotificationListener</c>),
/// called through its ABI by hand, as <c>MediaSessions</c> does: the WinRT projection would bring a
/// 25 MB library for two calls. Used to remove a notification from Windows' list once it's been
/// dealt with in HDE (clicked, closed, cleared). Works for unpackaged programs (checked: access
/// <i>Allowed</i>, notifications listed); following new ones needs package identity, which HDE
/// doesn't have, so <see cref="WindowsNotifications"/> watches Windows' database instead.
/// </summary>
public static unsafe class NotificationListener
{
    private const string ClassName = "Windows.UI.Notifications.Management.UserNotificationListener";
    private static readonly Guid IID_Statics = new("FF6123CF-4386-4AA3-B73D-B804E5B63B23");
    private const int Statics_Current = 6;
    private const int Listener_GetAccessStatus = 7, Listener_ClearNotifications = 12, Listener_RemoveNotification = 13;

    /// <summary>Whether HDE may read and remove notifications (UserNotificationListenerAccessStatus.Allowed).</summary>
    public static bool Allowed() => With(listener =>
    {
        int status;
        return ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(listener, Listener_GetAccessStatus))(listener, &status) == 0 && status == 1;
    });

    /// <summary>Removes one notification from Windows' list (the notification center's and the database's).</summary>
    public static bool Remove(long id) => With(listener => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(listener, Listener_RemoveNotification))(listener, (uint)id) == 0);

    /// <summary>Removes every notification from Windows' list.</summary>
    public static bool Clear() => With(listener => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(listener, Listener_ClearNotifications))(listener) == 0);

    /// <summary>Runs <paramref name="call"/> with the listener; false if Windows didn't give one.</summary>
    private static bool With(Func<IntPtr, bool> call)
    {
        // Any thread: one without COM gets the multithreaded apartment for the call (an STA thread keeps its own).
        var initialized = RoInitialize(1) >= 0;
        if (WindowsCreateString(ClassName, ClassName.Length, out var name) != 0)
        {
            if (initialized) RoUninitialize();
            return false;
        }
        IntPtr statics = IntPtr.Zero, listener = IntPtr.Zero;
        try
        {
            var iid = IID_Statics;
            if (RoGetActivationFactory(name, ref iid, out statics) != 0) return false;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(statics, Statics_Current))(statics, &listener) != 0 || listener == IntPtr.Zero) return false;
            return call(listener);
        }
        catch (Exception ex)
        {
            Log.Error("Windows' notification listener failed", ex);
            return false;
        }
        finally
        {
            if (listener != IntPtr.Zero) Marshal.Release(listener);
            if (statics != IntPtr.Zero) Marshal.Release(statics);
            WindowsDeleteString(name);
            if (initialized) RoUninitialize();
        }
    }

    private static void* Slot(IntPtr obj, int slot) => (*(void***)obj)[slot];

    [DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out IntPtr hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
}
