using System.Runtime.InteropServices;

namespace FeatherCalendar.App.Native;

/// <summary>바탕화면 아이콘 자리 알아내기 (셸 폴더 보기) — 달력이 아이콘을 가리지 않게 피해서 놓는 데 씀</summary>
internal static class DesktopIcons
{
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In, MarshalAs(UnmanagedType.Struct)] object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object pvarLoc, [In, MarshalAs(UnmanagedType.Struct)] ref object pvarLocRoot,
            int swClass, out int pHWND, int swfwOptions);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppvObject);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr phwnd);
        [PreserveSig] int ContextSensitiveHelp(int fEnterMode);
        [PreserveSig] int InsertMenusSB(IntPtr a, IntPtr b);
        [PreserveSig] int SetMenuSB(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int RemoveMenusSB(IntPtr a);
        [PreserveSig] int SetStatusTextSB(IntPtr a);
        [PreserveSig] int EnableModelessSB(int a);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr a, short b);
        [PreserveSig] int BrowseObject(IntPtr a, uint b);
        [PreserveSig] int GetViewStateStream(uint a, out IntPtr b);
        [PreserveSig] int GetControlWindow(uint a, out IntPtr b);
        [PreserveSig] int SendControlMsg(uint a, uint b, IntPtr c, IntPtr d, out IntPtr e);
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object ppshv);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        [PreserveSig] int GetFolder(ref Guid riid, out IntPtr ppv);
        [PreserveSig] int Item(int iItemIndex, out IntPtr ppidl);
        [PreserveSig] int ItemCount(uint uFlags, out int pcItems);
        [PreserveSig] int Items(uint uFlags, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetSelectionMarkedItem(out int piItem);
        [PreserveSig] int GetFocusedItem(out int piItem);
        [PreserveSig] int GetItemPosition(IntPtr pidl, out Win32.POINT ppt);
        [PreserveSig] int GetSpacing(out Win32.POINT ppt);
    }

    private static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    /// <summary>바탕화면 아이콘 사각형 (화면 물리 픽셀). 실패하면 빈 목록</summary>
    public static List<Win32.RECT> GetIconRects()
    {
        var list = new List<Win32.RECT>();
        object? shellWindows = null;
        var com = new List<object?>(); // 다 쓴 셸 개체는 놓아줌 (자리를 잡을 때마다 쌓이지 않게)
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidShellWindows);
            if (type == null) return list;
            shellWindows = Activator.CreateInstance(type);
            if (shellWindows is not IShellWindows sw) return list;
            object loc = 0; // CSIDL_DESKTOP
            object root = null!;
            var disp = sw.FindWindowSW(ref loc, ref root, 8 /* SWC_DESKTOP */, out _, 1 /* SWFO_NEEDDISPATCH */);
            com.Add(disp);
            if (disp is not IServiceProvider sp) return list;
            var sid = SidTopLevelBrowser;
            var iid = IidShellBrowser;
            if (sp.QueryService(ref sid, ref iid, out var browserObj) != 0) return list;
            com.Add(browserObj);
            if (browserObj is not IShellBrowser browser) return list;
            if (browser.QueryActiveShellView(out var viewObj) != 0) return list;
            com.Add(viewObj);
            if (viewObj is not IFolderView view) return list;
            if (view.ItemCount(2 /* SVGIO_ALLVIEW */, out int count) != 0) return list;
            view.GetSpacing(out var spacing);
            int w = Math.Max(48, spacing.X), h = Math.Max(48, spacing.Y);
            var origin = ListViewOrigin();
            for (int i = 0; i < count; i++)
            {
                if (view.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero) continue;
                try
                {
                    if (view.GetItemPosition(pidl, out var pt) == 0)
                        list.Add(new Win32.RECT { Left = origin.X + pt.X, Top = origin.Y + pt.Y, Right = origin.X + pt.X + w, Bottom = origin.Y + pt.Y + h });
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pidl);
                }
            }
        }
        catch (Exception)
        {
            // 셸이 응답하지 않으면 아이콘 피하기 없이 진행
        }
        finally
        {
            com.Add(shellWindows);
            foreach (var o in com)
                if (o != null && Marshal.IsComObject(o)) { try { Marshal.ReleaseComObject(o); } catch { } }
        }
        return list;
    }

    private static Win32.POINT ListViewOrigin()
    {
        var pt = new Win32.POINT();
        IntPtr defView = IntPtr.Zero;
        var progman = Win32.FindWindow("Progman", null);
        if (progman != IntPtr.Zero) defView = Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr worker = IntPtr.Zero;
        while (defView == IntPtr.Zero && (worker = Win32.FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            defView = Win32.FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero) return pt;
        var lv = Win32.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        if (lv == IntPtr.Zero) return pt;
        Win32.ClientToScreen(lv, ref pt);
        return pt;
    }
}
