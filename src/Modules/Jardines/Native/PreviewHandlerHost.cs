using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using static Jardines.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>
/// Shows a file through the preview handler Windows has for its type (PDF, Word, Excel, PowerPoint,
/// Outlook messages, fonts…): the same ones File Explorer's preview pane uses. They draw into a
/// child window this element provides; most run in Windows' own preview host process.
/// </summary>
internal sealed class PreviewHandlerHost : HwndHost
{
    private const string PreviewHandlerKey = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    private const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
    private const uint CLSCTX_INPROC_SERVER = 0x1, CLSCTX_LOCAL_SERVER = 0x4;
    private const uint STGM_READ = 0, STGM_SHARE_DENY_NONE = 0x40;

    private IntPtr _child;
    private IPreviewHandler? _handler;

    /// <summary>Whether Windows has a preview handler for this file's type.</summary>
    public static bool HasHandler(string path) => HandlerOf(path) is not null;

    /// <summary>Shows the file. False if there's no handler for it or it couldn't show it (then nothing is left running).</summary>
    public bool Open(string path)
    {
        Close();
        if (_child == IntPtr.Zero || HandlerOf(path) is not { } clsid) return false;
        object? instance = null;
        try
        {
            instance = Create(clsid);
            if (instance is not IPreviewHandler handler || !Initialize(instance, path)) return Fail(instance);
            GetClientRect(_child, out var r);
            handler.SetWindow(_child, ref r);
            handler.DoPreview();
            _handler = handler;
            return true;
        }
        catch (Exception ex)
        {
            Services.Log.Error($"Previewing {path} failed", ex);
            return Fail(instance);
        }
    }

    /// <summary>Unloads the preview (the handler lets go of the file).</summary>
    public void Close()
    {
        if (_handler is null) return;
        try { _handler.Unload(); } catch (Exception) { /* the preview host may already be gone */ }
        try { Marshal.FinalReleaseComObject(_handler); } catch (Exception) { }
        _handler = null;
    }

    private static bool Fail(object? instance)
    {
        if (instance is not null && Marshal.IsComObject(instance))
            try { Marshal.FinalReleaseComObject(instance); } catch (Exception) { }
        return false;
    }

    private static Guid? HandlerOf(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext) || Directory.Exists(path)) return null;
        var size = 64u;
        var sb = new StringBuilder((int)size);
        if (AssocQueryString(0, ASSOCSTR_SHELLEXTENSION, ext, PreviewHandlerKey, sb, ref size) != 0) return null;
        return Guid.TryParse(sb.ToString(), out var clsid) ? clsid : null;
    }

    /// <summary>In Windows' preview host when the handler is made for that (most are), otherwise in this process.</summary>
    private static object? Create(Guid clsid)
    {
        var unknown = new Guid("00000000-0000-0000-C000-000000000046");
        if (CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_LOCAL_SERVER, ref unknown, out var obj) == 0) return obj;
        return CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref unknown, out obj) == 0 ? obj : null;
    }

    /// <summary>Handlers take the file by path, as a shell item, or as a stream; whichever this one understands.</summary>
    private static bool Initialize(object handler, string path)
    {
        try
        {
            if (handler is IInitializeWithFile withFile)
            {
                withFile.Initialize(path, STGM_READ);
                return true;
            }
        }
        catch (Exception) { /* try the next way */ }
        try
        {
            if (handler is IInitializeWithItem withItem)
            {
                var iid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"); // IShellItem
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item) == 0 && item is not null)
                {
                    withItem.Initialize(item, STGM_READ);
                    return true;
                }
            }
        }
        catch (Exception) { }
        try
        {
            if (handler is IInitializeWithStream withStream
                && SHCreateStreamOnFileEx(path, STGM_READ | STGM_SHARE_DENY_NONE, 0, false, IntPtr.Zero, out var stream) == 0)
            {
                withStream.Initialize(stream, STGM_READ);
                return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _child = CreateWindowEx(0, "Static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0,
            Math.Max(1, (int)ActualWidth), Math.Max(1, (int)ActualHeight), hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, _child);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Close();
        DestroyWindow(hwnd.Handle);
        _child = IntPtr.Zero;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_handler is null || _child == IntPtr.Zero) return;
        // The child window is resized by the host first; the handler follows its client area.
        Dispatcher.BeginInvoke(() =>
        {
            if (_handler is null || _child == IntPtr.Zero) return;
            GetClientRect(_child, out var r);
            try { _handler.SetRect(ref r); } catch (Exception) { }
        });
    }

    private const int ASSOCSTR_SHELLEXTENSION = 16;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, StringBuilder? output, ref uint size);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? obj);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? item);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IntPtr template, out IStream stream);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height,
                                                IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPreviewHandler
    {
        void SetWindow(IntPtr hwnd, ref RECT rect);
        void SetRect(ref RECT rect);
        void DoPreview();
        void Unload();
        void SetFocus();
        void QueryFocus(out IntPtr hwnd);
        [PreserveSig] int TranslateAccelerator(IntPtr msg);
    }

    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile
    {
        void Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode);
    }

    [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithItem
    {
        void Initialize([MarshalAs(UnmanagedType.Interface)] object item, uint mode);
    }

    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream
    {
        void Initialize(IStream stream, uint mode);
    }
}
