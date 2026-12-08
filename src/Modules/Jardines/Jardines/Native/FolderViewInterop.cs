using System.Runtime.InteropServices;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Native;

// COM interfaces used to reach the desktop's folder view (the documented way to read and set
// desktop icon positions). Only the methods we call are named; the "_" placeholders keep the
// vtable slots in the right order and are never called.

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    [PreserveSig] int _Count();
    [PreserveSig] int _Item();
    [PreserveSig] int _NewEnum();
    [PreserveSig] int _Register();
    [PreserveSig] int _RegisterPending();
    [PreserveSig] int _Revoke();
    [PreserveSig] int _OnNavigate();
    [PreserveSig] int _OnActivated();

    [return: MarshalAs(UnmanagedType.IDispatch)]
    object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object pvarLoc,
                        [In, MarshalAs(UnmanagedType.Struct)] ref object pvarLocRoot,
                        int swClass, out int phwnd, int swfwOptions);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IComServiceProvider
{
    [PreserveSig]
    int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
}

[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    [PreserveSig] int _GetWindow();
    [PreserveSig] int _ContextSensitiveHelp();
    [PreserveSig] int _InsertMenusSB();
    [PreserveSig] int _SetMenuSB();
    [PreserveSig] int _RemoveMenusSB();
    [PreserveSig] int _SetStatusTextSB();
    [PreserveSig] int _EnableModelessSB();
    [PreserveSig] int _TranslateAcceleratorSB();
    [PreserveSig] int _BrowseObject();
    [PreserveSig] int _GetViewStateStream();
    [PreserveSig] int _GetControlWindow();
    [PreserveSig] int _SendControlMsg();
    [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out object ppshv);
}

[ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    // IFolderView
    [PreserveSig] int GetCurrentViewMode(out uint mode);
    [PreserveSig] int SetCurrentViewMode(uint mode);
    [PreserveSig] int GetFolder(ref Guid riid, out IntPtr ppv);
    [PreserveSig] int Item(int index, out IntPtr pidl);
    [PreserveSig] int ItemCount(uint flags, out int count);
    [PreserveSig] int Items(uint flags, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetSelectionMarkedItem(out int item);
    [PreserveSig] int GetFocusedItem(out int item);
    [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT pt);
    [PreserveSig] int GetSpacing(out POINT pt);
    [PreserveSig] int GetDefaultSpacing(out POINT pt);
    [PreserveSig] int GetAutoArrange();
    [PreserveSig] int SelectItem(int item, uint flags);
    [PreserveSig] int SelectAndPositionItems(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl,
                                             [MarshalAs(UnmanagedType.LPArray)] POINT[] apt, uint flags);
    // IFolderView2
    [PreserveSig] int _SetGroupBy();
    [PreserveSig] int _GetGroupBy();
    [PreserveSig] int _SetViewProperty();
    [PreserveSig] int _GetViewProperty();
    [PreserveSig] int _SetTileViewProperties();
    [PreserveSig] int _SetExtendedTileViewProperties();
    [PreserveSig] int _SetText();
    [PreserveSig] int SetCurrentFolderFlags(uint mask, uint flags);
    [PreserveSig] int GetCurrentFolderFlags(out uint flags);
    [PreserveSig] int _GetSortColumnCount();
    [PreserveSig] int _SetSortColumns();
    [PreserveSig] int _GetSortColumns();
    [PreserveSig] int _GetItem();
    [PreserveSig] int _GetVisibleItem();
    [PreserveSig] int GetSelectedItem(int start, out int item);
    [PreserveSig] int _GetSelection();
    [PreserveSig] int _GetSelectionState();
    [PreserveSig] int _InvokeVerbOnSelection();
    [PreserveSig] int SetViewModeAndIconSize(uint mode, int imageSize);
    [PreserveSig] int GetViewModeAndIconSize(out uint mode, out int imageSize);
}

internal static class ShellViewConstants
{
    public static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    public static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    public const int CSIDL_DESKTOP = 0;
    public const int SWC_DESKTOP = 8;
    public const int SWFO_NEEDDISPATCH = 1;
    public const uint SVGIO_ALLVIEW = 2;
    public const uint SVSI_POSITIONITEM = 0x80;
    public const uint FWF_AUTOARRANGE = 0x1;
    public const uint FWF_SNAPTOGRID = 0x4;
    public const uint FVM_ICON = 1;
}
