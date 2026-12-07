using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace FeatherCalendar.App.Native;

/// <summary>
/// 창을 바탕화면 층에 붙임: 바탕화면(Progman) 소유로 두고 항상 맨 아래에 머물게 함.
/// '바탕화면 보기(Win+D)'를 눌러도 사라지지 않게, 바탕화면이 앞에 오면 다시 보이게 함.
/// </summary>
internal static class DesktopPinner
{
    private static readonly List<WeakReference<Window>> Pinned = new();
    private static IntPtr _hook;
    private static Win32.WinEventDelegate? _hookProc; // GC 막기
    private static uint _taskbarCreated;

    public static IntPtr DesktopOwner()
    {
        var progman = Win32.FindWindow("Progman", null);
        return progman;
    }

    /// <param name="noActivate">눌러도 앞으로 나오지 않게 (달력). 메모지는 글을 써야 하므로 false</param>
    public static void Pin(Window w, bool noActivate)
    {
        var helper = new WindowInteropHelper(w);
        var hwnd = helper.EnsureHandle();
        var src = HwndSource.FromHwnd(hwnd);
        var ex = Win32.GetExStyle(hwnd);
        ex |= Win32.WS_EX_TOOLWINDOW;
        ex &= ~Win32.WS_EX_APPWINDOW;
        if (noActivate) ex |= Win32.WS_EX_NOACTIVATE;
        Win32.SetExStyle(hwnd, ex);
        Attach(hwnd);
        var state = new PinState { NoActivate = noActivate };
        PinStates[hwnd] = state;
        src?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == Win32.WM_WINDOWPOSCHANGING && !state.AllowFront)
            {
                var pos = Marshal.PtrToStructure<Win32.WINDOWPOS>(lParam);
                if ((pos.flags & Win32.SWP_NOZORDER) == 0 && pos.hwndInsertAfter != Win32.HWND_BOTTOM)
                {
                    pos.hwndInsertAfter = Win32.HWND_BOTTOM;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
            }
            else if (msg == Win32.WM_MOUSEACTIVATE && state.NoActivate)
            {
                handled = true;
                return new IntPtr(Win32.MA_NOACTIVATE);
            }
            else if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
            {
                // 탐색기가 다시 시작됨 → 새 바탕화면에 다시 붙임
                Attach(h);
            }
            return IntPtr.Zero;
        });
        w.StateChanged += (_, _) =>
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        };
        w.Closed += (_, _) => PinStates.Remove(hwnd);
        lock (Pinned) Pinned.Add(new WeakReference<Window>(w));
        EnsureHook();
    }

    private sealed class PinState
    {
        public bool NoActivate;
        public bool AllowFront;
    }

    private static readonly Dictionary<IntPtr, PinState> PinStates = new();

    /// <summary>메모지를 쓰는 동안에는 잠깐 앞으로 나올 수 있게</summary>
    public static void AllowFront(Window w, bool allow)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd != IntPtr.Zero && PinStates.TryGetValue(hwnd, out var st)) st.AllowFront = allow;
        if (!allow && hwnd != IntPtr.Zero) SendToBottom(hwnd);
    }

    private static void Attach(IntPtr hwnd)
    {
        var owner = DesktopOwner();
        if (owner != IntPtr.Zero) Win32.SetWindowLongPtr(hwnd, Win32.GWLP_HWNDPARENT, owner);
        SendToBottom(hwnd);
    }

    public static void SendToBottom(IntPtr hwnd) =>
        Win32.SetWindowPos(hwnd, Win32.HWND_BOTTOM, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);

    private static void EnsureHook()
    {
        if (_hook != IntPtr.Zero) return;
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        _hookProc = OnWinEvent;
        _hook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _hookProc, 0, 0, Win32.WINEVENT_OUTOFCONTEXT);
    }

    private static void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        var cls = Win32.ClassName(hwnd);
        if (cls is not ("Progman" or "WorkerW")) return;
        // 바탕화면이 앞에 옴 (Win+D 등) → 붙여 둔 창이 숨었으면 다시 보이게
        List<Window> alive = new();
        lock (Pinned)
        {
            foreach (var wr in Pinned.ToList())
            {
                if (wr.TryGetTarget(out var w)) alive.Add(w);
                else Pinned.Remove(wr);
            }
        }
        foreach (var w in alive)
        {
            if (!w.IsVisible || w.Tag as string == "hidden") continue;
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) continue;
            if (Win32.IsIconic(h) || !Win32.IsWindowVisible(h))
                Win32.ShowWindow(h, Win32.SW_SHOWNOACTIVATE);
            // 바탕화면 소유 창이 아니게 된 경우(탐색기 재시작 등) 다시 붙임
            if (Win32.GetWindowLongPtr(h, Win32.GWLP_HWNDPARENT) != DesktopOwner()) Attach(h);
        }
    }

    /// <summary>물리 픽셀 위치로 창 놓기 (모니터 배율이 달라도 정확하게)</summary>
    public static void PlacePhysical(Window w, int x, int y, int width, int height)
    {
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }
}
